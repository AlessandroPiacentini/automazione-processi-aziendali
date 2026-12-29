using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Domain.Validation;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

/// <summary>
/// Append-only con catena di hash. <see cref="AppendAsync"/> serializza con un
/// <see cref="SemaphoreSlim"/> di processo (due append concorrenti che leggessero lo stesso PrevHash
/// romperebbero la catena) e usa l'indice univoco su PrevHash come rete di sicurezza — se un secondo
/// processo scrivesse comunque (deploy multi-istanza futuro, oggi non previsto), il conflitto fa
/// fallire l'insert e si ritenta rileggendo la nuova tip, fino a 3 volte.
/// </summary>
public class AgentDecisionRepository(CrmDbContext dbContext) : IAgentDecisionRepository
{
    private static readonly SemaphoreSlim AppendLock = new(1, 1);
    private const int MaxAppendAttempts = 3;

    public async Task<AgentDecision> AppendAsync(PendingAgentDecision pending, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; attempt <= MaxAppendAttempts; attempt++)
        {
            await AppendLock.WaitAsync(cancellationToken);
            AgentDecision? decision = null;
            try
            {
                var tip = await dbContext.AgentDecisions.AsNoTracking()
                    .OrderByDescending(d => d.Timestamp)
                    .ThenByDescending(d => d.SequenceNumber)
                    .FirstOrDefaultAsync(cancellationToken);
                var prevHash = tip?.Hash ?? string.Empty;

                decision = AgentDecision.Create(
                    pending.RunId, pending.SequenceNumber, pending.DecisionType, pending.Target, pending.Chosen, pending.Outcome,
                    pending.Reasoning, pending.Confidence, pending.PlaybookVersion, prevHash,
                    pending.AlternativesJson, pending.SourcesJson, pending.Assumptions,
                    pending.PromptVersion, pending.TemplateVersionId, pending.ModelId,
                    pending.SupersedesDecisionId, pending.InputHash, pending.StateBeforeHash, pending.StateAfterHash);

                await dbContext.AgentDecisions.AddAsync(decision, cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);
                return decision;
            }
            catch (DbUpdateException) when (attempt < MaxAppendAttempts)
            {
                // Violazione dell'indice univoco su PrevHash: qualcosa ha scritto nel frattempo.
                // Si stacca solo l'entità appena tentata (non l'intero change tracker: il DbContext
                // scoped potrebbe avere altre modifiche pendenti di un chiamante più esterno, che
                // devono restare pronte per il prossimo SaveChanges) prima di ritentare con un
                // PrevHash fresco, altrimenti il tentativo successivo la re-inserirebbe insieme alla
                // nuova provocando un altro conflitto.
                if (decision is not null)
                {
                    dbContext.Entry(decision).State = EntityState.Detached;
                }
            }
            finally
            {
                AppendLock.Release();
            }
        }

        throw new InvalidOperationException("Impossibile accodare la decisione dopo 3 tentativi: la catena continua a essere modificata concorrentemente.");
    }

    public async Task<IReadOnlyList<AgentDecision>> GetByRunAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        return await dbContext.AgentDecisions.AsNoTracking()
            .Where(d => d.RunId == runId)
            .OrderBy(d => d.SequenceNumber)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AgentDecision>> GetByTargetAsync(string target, CancellationToken cancellationToken = default)
    {
        return await dbContext.AgentDecisions.AsNoTracking()
            .Where(d => d.Target == target)
            .OrderBy(d => d.Timestamp)
            .ToListAsync(cancellationToken);
    }

    public Task<AgentDecision?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.AgentDecisions.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public async Task<IReadOnlyList<AgentDecision>> GetDecisionChainForContactAsync(Guid contactId, CancellationToken cancellationToken = default)
    {
        var target = $"Contact:{contactId}";
        var byTarget = await dbContext.AgentDecisions.AsNoTracking()
            .Where(d => d.Target == target)
            .ToListAsync(cancellationToken);

        var activityDecisionIds = await dbContext.Activities.AsNoTracking()
            .Where(a => a.ContactId == contactId && a.DecisionId != null)
            .Select(a => a.DecisionId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);

        var byActivity = activityDecisionIds.Count > 0
            ? await dbContext.AgentDecisions.AsNoTracking().Where(d => activityDecisionIds.Contains(d.Id)).ToListAsync(cancellationToken)
            : [];

        return byTarget
            .Concat(byActivity)
            .DistinctBy(d => d.Id)
            .OrderBy(d => d.Timestamp)
            .ToList();
    }

    public async Task<AgentDecisionChainVerification> VerifyChainAsync(CancellationToken cancellationToken = default)
    {
        var all = await dbContext.AgentDecisions.AsNoTracking()
            .OrderBy(d => d.Timestamp)
            .ThenBy(d => d.SequenceNumber)
            .ToListAsync(cancellationToken);

        var expectedPrevHash = string.Empty;
        var checkedCount = 0;

        foreach (var decision in all)
        {
            checkedCount++;

            if (decision.PrevHash != expectedPrevHash)
            {
                return new AgentDecisionChainVerification(false, decision.Id, checkedCount);
            }

            var recomputed = DecisionHasher.ComputeHash(
                decision.PrevHash, decision.Timestamp, decision.DecisionType.ToString(), decision.Target, decision.Chosen, decision.Reasoning,
                decision.AlternativesJson, decision.SourcesJson, decision.Assumptions, decision.Confidence, decision.PlaybookVersion,
                decision.InputHash, decision.StateBeforeHash, decision.StateAfterHash);

            if (recomputed != decision.Hash)
            {
                return new AgentDecisionChainVerification(false, decision.Id, checkedCount);
            }

            expectedPrevHash = decision.Hash;
        }

        return new AgentDecisionChainVerification(true, null, checkedCount);
    }
}
