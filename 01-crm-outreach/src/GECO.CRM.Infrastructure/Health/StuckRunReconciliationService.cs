using GECO.CRM.Domain.Repositories;

namespace GECO.CRM.Infrastructure.Health;

/// <summary>
/// Un <see cref="GECO.CRM.Domain.Entities.AgentRun"/> lasciato <c>InCorso</c> da più
/// di 2 ore (processo morto a metà sessione, mai arrivato a <c>Complete</c>/<c>Fail</c>) va marcato
/// <c>Interrotto</c>: altrimenti resta "in corso" per sempre, sporcando ogni vista/report che filtra
/// sullo stato. <see cref="GECO.CRM.Domain.Entities.AgentRun.MarkInterrupted"/> è già idempotente
/// apposta per essere richiamata da qui a ogni tick senza doversi preoccupare dei run già
/// chiusi nel frattempo.
/// </summary>
public class StuckRunReconciliationService(IAgentRunRepository agentRunRepository, IUnitOfWork unitOfWork)
{
    private static readonly TimeSpan StuckThreshold = TimeSpan.FromHours(2);

    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        var stuckRuns = await agentRunRepository.GetStuckRunsAsync(StuckThreshold, cancellationToken);
        if (stuckRuns.Count == 0)
        {
            return 0;
        }

        foreach (var run in stuckRuns)
        {
            run.MarkInterrupted();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return stuckRuns.Count;
    }
}
