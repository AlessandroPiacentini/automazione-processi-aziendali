using GECO.Omni.Abstractions;

namespace GECO.Omni.Providers.OpenAi.Catalog;

/// <summary>
/// Catalogo dei modelli: schede complete (<see cref="AiModelInfo"/>), ricerca per nome e scelta per
/// requisiti. È la fonte unica per le regole di chiamata (<see cref="OpenAiModelCapabilities.For"/>) e per i
/// prezzi OpenAI (<c>GECO.Omni.Pricing</c>). I dati sono in <c>AiModelCatalog.OpenAi.cs</c>.
/// </summary>
public static partial class AiModelCatalog
{
    private static readonly Lazy<Dictionary<string, AiModelInfo>> PerNome = new(() =>
    {
        var d = new Dictionary<string, AiModelInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in All)
        {
            d[m.Id] = m;
            foreach (var s in m.Snapshots) d.TryAdd(s, m);
        }
        return d;
    });

    /// <summary>Tutte le schede.</summary>
    public static IReadOnlyList<AiModelInfo> All => OpenAi;

    /// <summary>
    /// La scheda di <paramref name="model"/>: per alias, per snapshot, con il prefisso di un router
    /// (<c>openai/gpt-5.4</c>) o con una data in coda non ancora in elenco (<c>gpt-4.1-2025-04-14</c>).
    /// Null se il modello non è in catalogo.
    /// </summary>
    public static AiModelInfo? Find(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return null;
        var nome = model.Trim();
        var slash = nome.LastIndexOf('/');
        if (slash >= 0) nome = nome[(slash + 1)..];

        if (PerNome.Value.TryGetValue(nome, out var m)) return m;
        return PerNome.Value.TryGetValue(SenzaData(nome), out m) ? m : null;
    }

    /// <summary>I modelli che soddisfano <paramref name="req"/>, nell'ordine di <paramref name="preference"/>.</summary>
    public static IReadOnlyList<AiModelInfo> Candidates(
        AiModelRequirements req, AiModelPreference preference = AiModelPreference.Smartest, TimeProvider? clock = null)
    {
        var oggi = req.UsableOn ?? DateOnly.FromDateTime((clock ?? TimeProvider.System).GetUtcNow().UtcDateTime);
        var ok = All.Where(m => Soddisfa(m, req, oggi));

        return preference switch
        {
            AiModelPreference.Cheapest => ok.OrderBy(BlendedPrice).ThenBy(m => m.Tier).ToList(),
            AiModelPreference.Fastest => ok.OrderByDescending(m => m.Speed ?? 0).ThenBy(BlendedPrice).ToList(),
            _ => ok.OrderBy(m => m.Status == AiModelStatus.Active ? 0 : 1)
                   .ThenBy(m => m.Tier)
                   .ThenByDescending(m => m.Intelligence ?? 0)
                   .ThenByDescending(m => m.ReleaseDate ?? DateOnly.MinValue)
                   .ToList(),
        };
    }

    /// <summary>Il primo candidato secondo <paramref name="preference"/>, o null se nessuno soddisfa i requisiti.</summary>
    public static AiModelInfo? Choose(AiModelRequirements req, AiModelPreference preference = AiModelPreference.Smartest, TimeProvider? clock = null) =>
        Candidates(req, preference, clock).FirstOrDefault();

    /// <summary>
    /// Prezzo misto per confrontare i modelli: 3 token di input per 1 di output, il rapporto tipico di
    /// estrazioni e classificazioni. Senza prezzo noto il modello va in fondo.
    /// </summary>
    public static decimal BlendedPrice(AiModelInfo m) =>
        m.Price is { } p ? (3 * p.Input + p.Output) / 4 : decimal.MaxValue;

    private static bool Soddisfa(AiModelInfo m, AiModelRequirements r, DateOnly giorno)
    {
        if (m.Kind != r.Kind) return false;
        if (!m.IsUsableOn(giorno)) return false;
        if (!r.IncludeDeprecated && m.Status != AiModelStatus.Active) return false;
        if ((m.Tools & r.Tools) != r.Tools) return false;
        if ((m.Features & r.Features) != r.Features) return false;
        if ((m.InputModalities & r.Input) != r.Input) return false;
        if ((m.Endpoints & r.Endpoints) != r.Endpoints) return false;
        if ((m.ProcessingTiers & r.ProcessingTiers) != r.ProcessingTiers) return false;
        if (r.MinContextWindow is { } c && !(m.ContextWindow >= c)) return false;
        if (r.MinOutputTokens is { } o && !(m.MaxOutputTokens >= o)) return false;
        if (r.Reasoning is { } rag && m.SupportsReasoning != rag) return false;
        if (r.ReasoningEffort is { } e && !m.ReasoningEfforts.Contains(e)) return false;
        if (r.NeedsTemperature && !m.SupportsTemperature) return false;
        if (r.NeedsVerbosity && !m.SupportsVerbosity) return false;
        if (r.MinIntelligence is { } i && !(m.Intelligence >= i)) return false;
        if (r.MinSpeed is { } s && !(m.Speed >= s)) return false;
        if (r.MaxInputPrice is { } pi && !(m.Price?.Input <= pi)) return false;
        if (r.MaxOutputPrice is { } po && !(m.Price?.Output <= po)) return false;
        return true;
    }

    // «gpt-4.1-2025-04-14» → «gpt-4.1».
    private static string SenzaData(string model) =>
        model.Length > 11 && model[^11] == '-' && DateOnly.TryParseExact(model[^10..], "yyyy-MM-dd", out _)
            ? model[..^11]
            : model;
}
