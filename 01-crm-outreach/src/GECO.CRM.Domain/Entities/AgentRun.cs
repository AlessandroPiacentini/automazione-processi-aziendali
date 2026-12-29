using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Una sessione di lavoro di un agente — il contenitore
/// delle <see cref="AgentDecision"/> che produce. A differenza di AgentDecision, non è append-only:
/// il run stesso avanza di stato (InCorso → Completato/Fallito/Interrotto) mentre lavora.
/// </summary>
public class AgentRun
{
    public Guid Id { get; private set; }
    /// <summary>Sourcing|Enrichment|Outreach|ResponseCheck|FollowUp|Analysis|Digest — stringa libera come da runbook, non un enum chiuso: nuovi tipi di run non richiedono una migrazione.</summary>
    public string RunType { get; private set; } = string.Empty;
    public AgentRole Role { get; private set; }
    public Guid? VerticalId { get; private set; }
    public string PlaybookVersion { get; private set; } = string.Empty;
    /// <summary>"schedule:daily-0900" | "manual:Alessandro" | "event:reply".</summary>
    public string TriggeredBy { get; private set; } = string.Empty;
    public DateTime StartedAt { get; private set; }
    public DateTime? CompletedAt { get; private set; }
    public RunStatus Status { get; private set; } = RunStatus.InCorso;
    public string? Error { get; private set; }
    public int ItemsProcessed { get; private set; }
    public int DecisionsCount { get; private set; }
    public int EscalationsCount { get; private set; }
    public double EstimatedCostUnits { get; private set; }
    public string? SummaryText { get; private set; }
    /// <summary>G12 — UNIQUE quando valorizzata. Una sessione riavviata con la stessa chiave riprende questo run invece di aprirne uno nuovo (verificato dal chiamante, non qui: Create non fa ricerche).</summary>
    public string? IdempotencyKey { get; private set; }

    private AgentRun()
    {
    }

    public static AgentRun Create(string runType, AgentRole role, string triggeredBy, Guid? verticalId = null, string? playbookVersion = null, string? idempotencyKey = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runType);
        ArgumentException.ThrowIfNullOrWhiteSpace(triggeredBy);

        return new AgentRun
        {
            Id = Guid.NewGuid(),
            RunType = runType,
            Role = role,
            VerticalId = verticalId,
            PlaybookVersion = string.IsNullOrWhiteSpace(playbookVersion) ? "none" : playbookVersion,
            TriggeredBy = triggeredBy,
            StartedAt = DateTime.UtcNow,
            Status = RunStatus.InCorso,
            IdempotencyKey = idempotencyKey
        };
    }

    public void IncrementItemsProcessed(int by = 1) => ItemsProcessed += by;

    public void IncrementDecisionsCount() => DecisionsCount++;

    public void IncrementEscalationsCount() => EscalationsCount++;

    public void Complete(string summaryText, double? additionalCostUnits = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(summaryText);
        if (Status != RunStatus.InCorso)
        {
            throw new InvalidOperationException($"Il run è già in stato {Status}: non può essere completato.");
        }

        Status = RunStatus.Completato;
        CompletedAt = DateTime.UtcNow;
        SummaryText = summaryText;
        if (additionalCostUnits.HasValue)
        {
            EstimatedCostUnits += additionalCostUnits.Value;
        }
    }

    public void Fail(string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        if (Status != RunStatus.InCorso)
        {
            throw new InvalidOperationException($"Il run è già in stato {Status}: non può fallire.");
        }

        Status = RunStatus.Fallito;
        CompletedAt = DateTime.UtcNow;
        Error = error;
    }

    /// <summary>Idempotente di proposito: un job periodico può rieseguire su run già chiusi.</summary>
    public void MarkInterrupted()
    {
        if (Status != RunStatus.InCorso)
        {
            return;
        }

        Status = RunStatus.Interrotto;
        CompletedAt = DateTime.UtcNow;
    }
}
