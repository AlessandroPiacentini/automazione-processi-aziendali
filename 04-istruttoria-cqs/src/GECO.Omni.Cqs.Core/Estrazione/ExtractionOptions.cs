using GECO.Omni.Cqs.Core.Validazione;

namespace GECO.Omni.Cqs.Core;

/// <summary>Opzioni di <see cref="SchemaGuidedDocumentExtractor"/>.</summary>
public sealed class ExtractionOptions
{
    /// <summary>
    /// Soglia minima di confidence per campo. Sotto questa soglia il campo viene marcato «da
    /// verificare» in <see cref="CampoEstratto.Nota"/> (innesca HIL in FASE 5). Default 0.7.
    /// </summary>
    public double MinFieldConfidence { get; init; } = 0.7;

    /// <summary>
    /// Confidence composita massima per un campo la cui validazione di formato fallisce (R3, §4.3:
    /// «un campo che non supera la validazione è a bassa confidence a prescindere da cosa dice
    /// l'LLM»). Un checksum CF/IBAN errato, una data implausibile o un importo fuori range vengono
    /// forzati a <c>Math.Min(confidenzaLlm, ConfidenzaMassimaFormatoNonValido)</c> — quindi, di
    /// default, sempre sotto <see cref="MinFieldConfidence"/>, garantendo il gating HIL a
    /// prescindere da quanto l'LLM si dichiari sicuro. Default 0.2.
    /// </summary>
    public double ConfidenzaMassimaFormatoNonValido { get; init; } = 0.2;

    /// <summary>Modello LLM da usare per l'estrazione. Null = default del provider configurato.</summary>
    public string? Model { get; init; }

    /// <summary>
    /// Soglie del gate di qualità immagine (R4 punto 2, §4.4). Usato solo da
    /// <see cref="VisionDocumentExtractor"/> — <see cref="SchemaGuidedDocumentExtractor"/> (percorso
    /// testo) lo ignora, non ha senso stimare sfocatura/skew su un PDF nativo.
    /// </summary>
    public QualitaImmagineOptions QualitaImmagine { get; init; } = new();
}
