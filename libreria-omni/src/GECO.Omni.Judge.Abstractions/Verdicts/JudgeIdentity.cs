namespace GECO.Omni.Judge;

/// <summary>Identifica chi ha emesso un <see cref="Verdict"/> o una <see cref="Diagnosis"/>.</summary>
/// <param name="JudgeId">Identificativo del judge, es. "llm:anthropic/claude-sonnet-5".</param>
/// <param name="Kind">Tipo di judge: "llm" | "heuristic" | "hybrid" (rubrica mista, criteri euristici e LLM fusi) | "panel" | "human".</param>
/// <param name="Model">Modello LLM usato, se applicabile.</param>
/// <param name="PromptVersion">Versione del prompt usato, per riproducibilità e audit.</param>
public sealed record JudgeIdentity(
    string JudgeId,
    string Kind,
    string? Model = null,
    string? PromptVersion = null);
