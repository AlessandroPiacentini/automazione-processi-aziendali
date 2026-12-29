using System.Text.Json;

namespace GECO.Omni.Judge;

/// <summary>
/// Singola prova raccolta durante un giudizio. Immutabile, citabile via <see cref="EvidenceId"/>
/// da un <see cref="EvidenceRef"/>.
/// </summary>
/// <param name="EvidenceId">Identificativo univoco (tipicamente un ULID), generato dal collector.</param>
/// <param name="Kind">
/// Tipo di evidenza, es. "log.excerpt", "probe.result", "crash.dump", "metric.series",
/// "test.result", "conversation.turn". Usato per il routing e per il filtro in <see cref="EvidenceRequest"/>.
/// </param>
/// <param name="Source">Provenienza dell'evidenza, es. "probe:sys_memory", "log:/var/log/app.log", "run:abc123".</param>
/// <param name="CollectedAt">Istante di raccolta dell'evidenza.</param>
/// <param name="Content">Rappresentazione testuale dell'evidenza, usata nel prompt del judge.</param>
/// <param name="StructuredContent">Payload strutturato originale, se disponibile.</param>
/// <param name="TokenEstimate">Stima dei token occupati da <see cref="Content"/>, usata per il budgeting delle evidenze.</param>
/// <param name="Severity">Severità dell'evidenza. Default <see cref="EvidenceSeverity.Info"/>.</param>
public sealed record Evidence(
    string EvidenceId,
    string Kind,
    string Source,
    DateTimeOffset CollectedAt,
    string Content,
    JsonElement? StructuredContent,
    int TokenEstimate,
    EvidenceSeverity Severity = EvidenceSeverity.Info);
