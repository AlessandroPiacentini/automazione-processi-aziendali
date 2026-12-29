namespace GECO.Omni.Abstractions;

/// <summary>Quando un modello accetta <c>temperature</c>.</summary>
public enum AiTemperatureSupport
{
    /// <summary>Sempre (gpt-4.1, gpt-4o e i modelli non OpenAI).</summary>
    Always,
    /// <summary>Solo con ragionamento <c>none</c> (gpt-5.1 e successivi): con qualunque altro livello la richiesta viene rifiutata.</summary>
    OnlyWithoutReasoning,
    /// <summary>Mai (serie o, gpt-5 di agosto 2025, gpt-6-astra, gpt-6.1-sol).</summary>
    Never,
}

/// <summary>
/// Cosa accetta un modello: <c>temperature</c>, livelli di ragionamento, <c>verbosity</c>.
/// Prima i provider distinguevano i modelli di ragionamento dal nome che comincia per «o»: gpt-5 e
/// gpt-6 ricevevano <c>temperature</c> e la richiesta veniva rifiutata.
///
/// <para>
/// È il modello di dati: come ricavare le capacità di un modello <i>di un fornitore</i> (catalogo, tabella per
/// prefisso) è del pacchetto di quel fornitore — per OpenAI <c>GECO.Omni.Providers.OpenAi.Catalog</c>.
/// </para>
/// </summary>
public sealed record AiModelCapabilities
{
    private static readonly AiReasoningEffortLevel[] Ordine =
    [
        AiReasoningEffortLevel.None, AiReasoningEffortLevel.Minimal, AiReasoningEffortLevel.Low,
        AiReasoningEffortLevel.Medium, AiReasoningEffortLevel.High, AiReasoningEffortLevel.XHigh,
        AiReasoningEffortLevel.Max,
    ];

    /// <summary>Il prefisso della tabella che ha riconosciuto il modello, o la famiglia dedotta.</summary>
    public required string Family { get; init; }

    public required AiTemperatureSupport Temperature { get; init; }

    /// <summary>Livelli di ragionamento ammessi; vuoto se il modello non ragiona.</summary>
    public required IReadOnlyList<AiReasoningEffortLevel> ReasoningEfforts { get; init; }

    public bool SupportsVerbosity { get; init; }

    /// <summary>False se il modello non è in tabella e le capacità sono dedotte dalla famiglia.</summary>
    public bool Known { get; init; } = true;

    public bool SupportsReasoning => ReasoningEfforts.Count > 0;

    /// <summary>
    /// Il livello più vicino a <paramref name="requested"/> fra quelli ammessi; a parità di distanza
    /// il più alto, per non peggiorare la qualità chiesta. Null se il modello non ragiona.
    /// </summary>
    public AiReasoningEffortLevel? Adapt(AiReasoningEffortLevel requested)
    {
        if (!SupportsReasoning) return null;
        if (ReasoningEfforts.Contains(requested)) return requested;

        var r = Array.IndexOf(Ordine, requested);
        return ReasoningEfforts
            .OrderBy(l => Math.Abs(Array.IndexOf(Ordine, l) - r))
            .ThenByDescending(l => Array.IndexOf(Ordine, l))
            .First();
    }

    /// <summary>
    /// Traduce le preferenze del chiamante in quello che il modello accetta davvero.
    /// <list type="bullet">
    /// <item>livello di ragionamento non ammesso → il più vicino (<see cref="Adapt"/>);</item>
    /// <item><c>temperature</c> su un modello che la accetta solo senza ragionamento, senza un livello
    /// richiesto → si chiede <c>none</c>: chi fissa la temperatura (tipicamente 0 per estrazioni
    /// ripetibili) vuole il comportamento di un modello classico, non il ragionamento predefinito
    /// (<c>medium</c>) che la farebbe rifiutare;</item>
    /// <item><c>temperature</c> con un livello diverso da <c>none</c>, o su un modello che non la accetta
    /// mai → tolta;</item>
    /// <item><c>verbosity</c> su un modello che non la supporta → tolta.</item>
    /// </list>
    /// Ogni adattamento è descritto in <see cref="AiModelRequestPlan.Adjustments"/>, per il log.
    /// </summary>
    public AiModelRequestPlan Plan(float? temperature, AiReasoningEffortLevel? effort, AiVerbosity? verbosity)
    {
        var note = new List<string>();

        AiReasoningEffortLevel? livello = null;
        if (effort is { } richiesto)
        {
            livello = Adapt(richiesto);
            if (livello is null)
                note.Add($"reasoning {richiesto} ignorato: {Family} non ragiona");
            else if (livello != richiesto)
                note.Add($"reasoning {richiesto} non ammesso da {Family}: uso {livello}");
        }

        float? temp = null;
        if (temperature is { } t)
        {
            switch (Temperature)
            {
                case AiTemperatureSupport.Always:
                    temp = t;
                    break;
                case AiTemperatureSupport.OnlyWithoutReasoning when livello is null
                                                                 && ReasoningEfforts.Contains(AiReasoningEffortLevel.None):
                    livello = AiReasoningEffortLevel.None;
                    temp = t;
                    note.Add($"temperature {t} senza reasoning: chiedo reasoning None, l'unico con cui {Family} la accetta");
                    break;
                case AiTemperatureSupport.OnlyWithoutReasoning when livello == AiReasoningEffortLevel.None:
                    temp = t;
                    break;
                default:
                    note.Add($"temperature {t} tolta: {Family} non la accetta" +
                             (livello is { } l ? $" con reasoning {l}" : ""));
                    break;
            }
        }

        AiVerbosity? verb = null;
        if (verbosity is { } v)
        {
            if (SupportsVerbosity) verb = v;
            else note.Add($"verbosity {v} tolta: {Family} non la supporta");
        }

        return new AiModelRequestPlan(temp, livello, verb, note);
    }
}

/// <summary>Quello che si manda davvero al modello, con le note sugli adattamenti fatti.</summary>
public sealed record AiModelRequestPlan(
    float? Temperature,
    AiReasoningEffortLevel? ReasoningEffort,
    AiVerbosity? Verbosity,
    IReadOnlyList<string> Adjustments);
