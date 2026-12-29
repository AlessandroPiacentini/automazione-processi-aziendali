namespace GECO.Omni.Judge;

/// <summary>
/// Porta per la raccolta di evidenze. Le implementazioni concrete vivono nei pacchetti
/// <c>GECO.Omni.Judge.Evidence.*</c> (probe, log, telemetria, run di agenti).
/// </summary>
public interface IEvidenceCollector
{
    /// <summary>Identificativo del collector (es. "probes"). Usato per diagnostica e routing.</summary>
    string CollectorId { get; }

    /// <summary>True se questo collector sa raccogliere evidenze per il soggetto e la richiesta indicati.</summary>
    bool CanCollect(JudgmentSubject subject, EvidenceRequest request);

    /// <summary>Raccoglie le evidenze per il soggetto indicato, rispettando la richiesta.</summary>
    IAsyncEnumerable<Evidence> CollectAsync(
        JudgmentSubject subject, EvidenceRequest request, CancellationToken ct);
}
