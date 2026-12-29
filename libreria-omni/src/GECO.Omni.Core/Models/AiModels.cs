namespace GECO.Omni.Core;

/// <summary>
/// Nomi dei modelli OpenAI. Stato verificato su developers.openai.com/api/docs (modelli e deprecazioni)
/// il 2026-09-30. Quello che un modello accetta (temperature, livelli di ragionamento, verbosity) è in
/// <see cref="GECO.Omni.Abstractions.AiModelCapabilities"/>; i prezzi in <c>GECO.Omni.Pricing</c>.
/// </summary>
public static class AiModels
{
    // ─── GPT-6 (settembre 2026) ─────────────────────────────────────────────
    /// <summary>Il più capace. Niente temperature; ragionamento low…max (niente none).</summary>
    public const string Gpt6Astra = "gpt-6-astra";
    /// <summary>Ragionamento low…max (niente none).</summary>
    public const string Gpt61Sol = "gpt-6.1-sol";
    public const string Gpt6Sol = "gpt-6-sol";
    /// <summary>Il più economico della famiglia; temperature solo con ragionamento none.</summary>
    public const string Gpt6Luna = "gpt-6-luna";

    // ─── GPT-5.x ────────────────────────────────────────────────────────────
    public const string Gpt56Sol = "gpt-5.6-sol";
    public const string Gpt56Terra = "gpt-5.6-terra";
    public const string Gpt56Luna = "gpt-5.6-luna";
    public const string Gpt55 = "gpt-5.5";
    public const string Gpt54 = "gpt-5.4";
    public const string Gpt54Mini = "gpt-5.4-mini";
    public const string Gpt54Nano = "gpt-5.4-nano";
    public const string Gpt52 = "gpt-5.2";
    public const string Gpt51 = "gpt-5.1";

    [Obsolete("Snapshot gpt-5-2025-08-07 spento l'11/12/2026: usare gpt-5.1 o successivi.")]
    public const string Gpt5 = "gpt-5";
    [Obsolete("Snapshot spento l'11/12/2026: usare gpt-5.4-mini.")]
    public const string Gpt5Mini = "gpt-5-mini";
    [Obsolete("Snapshot spento l'11/12/2026: usare gpt-5.4-nano.")]
    public const string Gpt5Nano = "gpt-5-nano";

    // ─── GPT-4.1 / 4o ───────────────────────────────────────────────────────
    /// <summary>Attivo, nessuna data di spegnimento.</summary>
    public const string Gpt41 = "gpt-4.1";
    /// <summary>Attivo, nessuna data di spegnimento.</summary>
    public const string Gpt41Mini = "gpt-4.1-mini";
    [Obsolete("Spento il 23/10/2026: sostituto indicato da OpenAI gpt-5.6-luna.")]
    public const string Gpt41Nano = "gpt-4.1-nano";
    public const string Gpt4o = "gpt-4o";
    public const string Gpt4oMini = "gpt-4o-mini";

    // ─── Serie o ────────────────────────────────────────────────────────────
    [Obsolete("Spento l'11/12/2026.")]
    public const string O3 = "o3";
    [Obsolete("Spento il 23/10/2026: sostituto indicato da OpenAI gpt-5.6-terra.")]
    public const string O4Mini = "o4-mini";
    [Obsolete("Spento il 23/10/2026.")]
    public const string O3Mini = "o3-mini";
    [Obsolete("Spento il 23/10/2026.")]
    public const string O1 = "o1";
    [Obsolete("Spento il 23/10/2026.")]
    public const string O1Pro = "o1-pro";
    [Obsolete("Non più nel listino OpenAI.")]
    public const string O1Mini = "o1-mini";

    [Obsolete("Spento il 23/10/2026.")]
    public const string Gpt4Turbo = "gpt-4-turbo";
    [Obsolete("Spento il 23/10/2026.")]
    public const string Gpt4_0613 = "gpt-4-0613";
}
