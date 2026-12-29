using GECO.Omni.Judge.Core.Policies;

namespace GECO.Omni.Judge.Core;

/// <summary>
/// Root options bound dalla sezione di configurazione <c>GECOOmniJudge</c> (§13.2).
/// Proprietà mutabili (<c>set</c>, non <c>init</c>): devono restare assegnabili dal delegate
/// <c>Action&lt;JudgeCoreOptions&gt;</c> passato a <c>AddOmniJudgeCore</c>, che opera su
/// un'istanza già costruita.
/// </summary>
public sealed class JudgeCoreOptions
{
    /// <summary>Chiave del provider LLM usato dal judge (keyed <c>IAiResponsesClient</c>).</summary>
    public string ProviderKey { get; set; } = "anthropic";

    /// <summary>Modello LLM da usare; null = default del provider.</summary>
    public string? Model { get; set; }

    /// <summary>Temperatura del judge LLM.</summary>
    public float Temperature { get; set; } = 0f;

    /// <summary>
    /// Seed del judge LLM — best-effort, non un
    /// determinismo garantito nemmeno insieme a <see cref="Temperature"/> 0. <c>null</c> = nessun seed
    /// inviato (comportamento invariato).
    /// </summary>
    public long? Seed { get; set; }

    /// <summary>Tetto token per le evidenze incluse nel prompt del judge.</summary>
    public int MaxEvidenceTokens { get; set; } = 24_000;

    /// <summary>Numero massimo di retry quando il verdetto LLM non supera la validazione strutturale.</summary>
    public int MaxVerdictRetries { get; set; } = 1;

    /// <summary>
    /// Numero massimo di retry, con backoff esponenziale, specificamente per errori HTTP 429
    /// (rate limit) del provider LLM — orthogonale a <see cref="MaxVerdictRetries"/> (che copre
    /// verdetti malformati/strutturalmente invalidi, non errori di trasporto). Un rate limit è
    /// quasi sempre transitorio (l'header/messaggio del provider indica tipicamente un ritardo di
    /// pochi secondi): senza attesa, un retry immediato ripete lo stesso 429 e degrada a un
    /// verdetto <see cref="VerdictOutcome.Inconclusive"/> — misurato che questo succede fino
    /// all'80%+ delle chiamate quando più giudizi concorrenti competono per lo stesso budget TPM
    /// (<c>cqs-task-giudice-robusto.md</c>, ensemble di <c>CoerenzaDocumentaleGate</c>). Default 4
    /// (oltre al tentativo iniziale, quindi fino a 5 chiamate totali su rate limit persistente).
    /// </summary>
    public int MaxRateLimitRetries { get; set; } = 4;

    /// <summary>Se true, consente ai collector di invocare probe <c>Mutating</c> (mai <c>Destructive</c>).</summary>
    public bool AllowMutatingProbes { get; set; }

    /// <summary>Parallelismo massimo per il fan-out dei collector di evidenze in <c>EvidenceCollectionStep</c>.</summary>
    public int MaxDegreeOfParallelism { get; set; } = 4;

    /// <summary>
    /// Pattern regex aggiuntivi (oltre ai pattern base: api key, bearer token, connection string)
    /// per la redazione dei segreti nel contenuto delle evidenze. Vedi <c>EvidenceScrubber</c>.
    /// </summary>
    public IReadOnlyList<string> AdditionalScrubPatterns { get; set; } = [];

    /// <summary>Configurazione del panel multi-judge, se abilitato.</summary>
    public PanelOptions? Panel { get; set; }

    /// <summary>Configurazione della diagnosi agentica.</summary>
    public DiagnosisOptions Diagnosis { get; set; } = new();

    /// <summary>Configurazione della calibrazione della confidenza.</summary>
    public CalibrationOptions Calibration { get; set; } = new();

    /// <summary>Configurazione delle policy di base (<c>ThresholdGatePolicy</c>, <c>CriterionSeverityAlertPolicy</c>).</summary>
    public JudgePoliciesOptions Policies { get; set; } = new();
}
