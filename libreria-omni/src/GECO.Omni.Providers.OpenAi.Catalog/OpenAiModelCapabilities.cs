using GECO.Omni.Abstractions;

namespace GECO.Omni.Providers.OpenAi.Catalog;

/// <summary>
/// Le capacità di un modello OpenAI (e dei modelli compatibili con i suoi nomi): <c>temperature</c>, livelli di
/// ragionamento, <c>verbosity</c>. Prima i provider distinguevano i modelli di ragionamento dal nome che comincia per
/// «o»: gpt-5 e gpt-6 ricevevano <c>temperature</c> e la richiesta veniva rifiutata.
/// <para>
/// Fonte: <see cref="AiModelCatalog"/> per i modelli schedati; per gli altri una tabella per prefisso
/// (developers.openai.com/api/docs, guide «reasoning» e «latest-model», 2026-09-30). Il riconoscimento è per prefisso,
/// così valgono anche gli snapshot datati (<c>gpt-4.1-2025-04-14</c>) e le varianti (<c>-mini</c>, <c>-nano</c>,
/// <c>-pro</c>); il prefisso più lungo vince. Un modello sconosciuto viene classificato per famiglia (vedi <see cref="For"/>).
/// </para>
/// </summary>
public static class OpenAiModelCapabilities
{
    private static readonly AiReasoningEffortLevel[] Ordine =
    [
        AiReasoningEffortLevel.None, AiReasoningEffortLevel.Minimal, AiReasoningEffortLevel.Low,
        AiReasoningEffortLevel.Medium, AiReasoningEffortLevel.High, AiReasoningEffortLevel.XHigh,
        AiReasoningEffortLevel.Max,
    ];

    private static readonly AiReasoningEffortLevel[] Serie_o =
        [AiReasoningEffortLevel.Low, AiReasoningEffortLevel.Medium, AiReasoningEffortLevel.High];

    private static readonly AiReasoningEffortLevel[] Gpt5 =
        [AiReasoningEffortLevel.Minimal, AiReasoningEffortLevel.Low, AiReasoningEffortLevel.Medium, AiReasoningEffortLevel.High];

    private static readonly AiReasoningEffortLevel[] Gpt51 =
        [AiReasoningEffortLevel.None, AiReasoningEffortLevel.Low, AiReasoningEffortLevel.Medium, AiReasoningEffortLevel.High];

    private static readonly AiReasoningEffortLevel[] Gpt52 =
        [AiReasoningEffortLevel.None, AiReasoningEffortLevel.Low, AiReasoningEffortLevel.Medium, AiReasoningEffortLevel.High,
         AiReasoningEffortLevel.XHigh];

    private static readonly AiReasoningEffortLevel[] ConMax =
        [AiReasoningEffortLevel.None, AiReasoningEffortLevel.Low, AiReasoningEffortLevel.Medium, AiReasoningEffortLevel.High,
         AiReasoningEffortLevel.XHigh, AiReasoningEffortLevel.Max];

    private static readonly AiReasoningEffortLevel[] ConMaxSenzaNone =
        [AiReasoningEffortLevel.Low, AiReasoningEffortLevel.Medium, AiReasoningEffortLevel.High,
         AiReasoningEffortLevel.XHigh, AiReasoningEffortLevel.Max];

    private static AiModelCapabilities Classico(string f) =>
        new() { Family = f, Temperature = AiTemperatureSupport.Always, ReasoningEfforts = [] };

    private static AiModelCapabilities Ragiona(string f, AiReasoningEffortLevel[] livelli) => new()
    {
        Family = f,
        Temperature = livelli.Contains(AiReasoningEffortLevel.None)
            ? AiTemperatureSupport.OnlyWithoutReasoning
            : AiTemperatureSupport.Never,
        ReasoningEfforts = livelli,
        SupportsVerbosity = f.StartsWith("gpt-", StringComparison.Ordinal),
    };

    // Prefisso → capacità. Il prefisso più lungo vince: «gpt-5.4-mini» cade su «gpt-5.4», «gpt-5-pro» su
    // «gpt-5-pro» e non su «gpt-5».
    private static readonly (string Prefisso, AiModelCapabilities Cap)[] Tabella =
    [
        ("gpt-3.5", Classico("gpt-3.5")),
        ("gpt-4", Classico("gpt-4")),
        ("gpt-4o", Classico("gpt-4o")),
        ("gpt-4.1", Classico("gpt-4.1")),

        ("o1", Ragiona("o1", Serie_o)),
        ("o3", Ragiona("o3", Serie_o)),
        ("o4", Ragiona("o4", Serie_o)),

        ("gpt-5", Ragiona("gpt-5", Gpt5)),
        ("gpt-5-pro", Ragiona("gpt-5-pro", [AiReasoningEffortLevel.High])),
        ("gpt-5.1", Ragiona("gpt-5.1", Gpt51)),
        ("gpt-5.2", Ragiona("gpt-5.2", Gpt52)),
        ("gpt-5.3", Ragiona("gpt-5.3", Gpt52)),
        ("gpt-5.4", Ragiona("gpt-5.4", Gpt52)),
        ("gpt-5.5", Ragiona("gpt-5.5", Gpt52)),
        ("gpt-5.6", Ragiona("gpt-5.6", ConMax)),

        ("gpt-6", Ragiona("gpt-6", ConMax)),
        ("gpt-6-astra", Ragiona("gpt-6-astra", ConMaxSenzaNone)),
        ("gpt-6.1", Ragiona("gpt-6.1", ConMaxSenzaNone)),
    ];

    /// <summary>
    /// Le capacità di <paramref name="model"/>. Accetta il prefisso di un router (<c>openai/gpt-5.4</c>).
    /// Un modello non in tabella viene dedotto: <c>o</c>+cifra → serie o; <c>gpt-N</c> con N ≥ 5 →
    /// modello di ragionamento che accetta tutti i livelli e <c>temperature</c> solo con <c>none</c>;
    /// tutto il resto (Claude, Llama, Qwen…) → classico, come prima.
    /// </summary>
    public static AiModelCapabilities For(string? model)
    {
        // Prima la scheda del catalogo (per modello, non per famiglia: gpt-5.5-pro non ammette «none» come
        // gpt-5.5); la tabella per prefissi resta per le varianti e i modelli non ancora schedati.
        if (AiModelCatalog.Find(model) is { Kind: AiModelKind.Text } scheda)
            return scheda.Capabilities;

        var nome = (model ?? string.Empty).Trim().ToLowerInvariant();
        var slash = nome.LastIndexOf('/');
        if (slash >= 0) nome = nome[(slash + 1)..];

        (string Prefisso, AiModelCapabilities Cap)? migliore = null;
        foreach (var voce in Tabella)
        {
            if (!CorrispondeA(nome, voce.Prefisso)) continue;
            if (migliore is null || voce.Prefisso.Length > migliore.Value.Prefisso.Length)
                migliore = voce;
        }
        if (migliore is { } m) return m.Cap;

        if (nome.Length > 1 && nome[0] == 'o' && char.IsDigit(nome[1]))
            return Ragiona(nome, Serie_o) with { Known = false };

        if (nome.StartsWith("gpt-", StringComparison.Ordinal)
            && int.TryParse(new string(nome[4..].TakeWhile(char.IsDigit).ToArray()), out var major)
            && major >= 5)
            return Ragiona(nome, [.. Ordine]) with { Known = false };

        return Classico(string.IsNullOrEmpty(nome) ? "sconosciuto" : nome) with { Known = false };
    }

    // «gpt-4» deve riconoscere «gpt-4-turbo» e «gpt-4-0613», non «gpt-4o» né «gpt-4.1»: il prefisso vale solo
    // se il nome finisce lì o continua con un separatore. Il punto non è un separatore: ogni versione
    // puntata ha la sua voce, e una non ancora in tabella («gpt-5.7») cade nella deduzione per famiglia
    // invece di ereditare le regole di «gpt-5».
    private static bool CorrispondeA(string nome, string prefisso) =>
        nome.StartsWith(prefisso, StringComparison.Ordinal)
        && (nome.Length == prefisso.Length || nome[prefisso.Length] is '-' or ':' or '@');
}
