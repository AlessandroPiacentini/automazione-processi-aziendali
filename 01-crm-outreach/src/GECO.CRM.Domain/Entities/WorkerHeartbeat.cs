namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Un battito del Worker — una riga per
/// <see cref="WorkerName"/>, aggiornata in place a ogni tick (non append-only, a differenza di
/// <see cref="AgentDecision"/>): non serve uno storico dei battiti, solo l'ultimo. Una riga assente
/// per un dato worker significa "non ha mai fatto un tick da quando esiste questa tabella", non
/// "sano" — a differenza di <see cref="GuardrailState"/>, dove l'assenza vale come default sicuro.
/// </summary>
public class WorkerHeartbeat
{
    public Guid Id { get; private set; }
    public string WorkerName { get; private set; } = string.Empty;
    public string InstanceId { get; private set; } = string.Empty;
    public DateTime LastBeatAt { get; private set; }
    public string Status { get; private set; } = string.Empty;
    public string? LastTickSummary { get; private set; }
    public string Version { get; private set; } = string.Empty;

    /// <summary>
    /// Necessario perché <see cref="IWorkerHealthService"/>
    /// (Infrastructure/Health) vive nel processo Web, senza accesso alle opzioni di configurazione del
    /// Worker: il tick interval va persistito qui, valorizzato dal worker che scrive il battito, così
    /// "sano entro 3× il proprio intervallo" resta calcolabile da soli i dati salvati.
    /// </summary>
    public int TickIntervalSeconds { get; private set; }

    private WorkerHeartbeat()
    {
    }

    public static WorkerHeartbeat Create(
        string workerName, string instanceId, string status, string? lastTickSummary, int tickIntervalSeconds, string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        if (tickIntervalSeconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tickIntervalSeconds), "L'intervallo di tick deve essere positivo.");
        }

        return new WorkerHeartbeat
        {
            Id = Guid.NewGuid(),
            WorkerName = workerName,
            InstanceId = instanceId,
            Status = status,
            LastTickSummary = lastTickSummary,
            TickIntervalSeconds = tickIntervalSeconds,
            Version = version,
            LastBeatAt = DateTime.UtcNow
        };
    }

    public void RecordBeat(string instanceId, string status, string? lastTickSummary, int tickIntervalSeconds, string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(instanceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(status);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        if (tickIntervalSeconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tickIntervalSeconds), "L'intervallo di tick deve essere positivo.");
        }

        InstanceId = instanceId;
        Status = status;
        LastTickSummary = lastTickSummary;
        TickIntervalSeconds = tickIntervalSeconds;
        Version = version;
        LastBeatAt = DateTime.UtcNow;
    }
}
