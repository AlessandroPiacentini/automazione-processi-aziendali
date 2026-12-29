using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Repositories;

public interface IAgentRunRepository
{
    Task<AgentRun?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task AddAsync(AgentRun run, CancellationToken cancellationToken = default);

    Task<AgentRunSearchResult> SearchAsync(AgentRunSearchQuery query, CancellationToken cancellationToken = default);

    /// <summary>G12 — usato da outreach_start_run per riprendere un run invece di aprirne uno nuovo.</summary>
    Task<AgentRun?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken = default);

    /// <summary>
    /// Run in <see cref="RunStatus.InCorso"/> il cui <see cref="AgentRun.StartedAt"/> è
    /// più vecchio di <paramref name="threshold"/>. Entità tracciate (non <c>AsNoTracking</c>): il
    /// chiamante deve poterle modificare (<see cref="AgentRun.MarkInterrupted"/>) e salvare.
    /// </summary>
    Task<IReadOnlyList<AgentRun>> GetStuckRunsAsync(TimeSpan threshold, CancellationToken cancellationToken = default);

    /// <summary>Costo totale (tutti i run) e per verticale, per /analytics. Somma su AgentRuns.EstimatedCostUnits, non su SearchAsync (paginato/limitato a 200).</summary>
    Task<AgentRunCostSummary> GetCostSummaryAsync(CancellationToken cancellationToken = default);
}

/// <summary>CostByVertical include solo i run con VerticalId valorizzato (i run globali/senza verticale contribuiscono solo a TotalCost).</summary>
public sealed record AgentRunCostSummary(double TotalCost, IReadOnlyDictionary<Guid, double> CostByVertical);

/// <summary>Role/From/To servono ai filtri di `/audit` (tipo/ruolo/verticale/periodo).</summary>
public sealed record AgentRunSearchQuery(
    string? RunType = null, Guid? VerticalId = null, RunStatus? Status = null,
    AgentRole? Role = null, DateTime? From = null, DateTime? To = null,
    int Page = 1, int PageSize = 25);

public sealed record AgentRunSearchResult(IReadOnlyList<AgentRun> Items, int TotalCount, int Page, int PageSize);
