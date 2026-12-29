namespace GECO.Omni.Judge.Core.Judges.Prompts;

/// <summary>
/// Versioni del prompt del judge LLM, costanti nel codice. Ogni <see cref="JudgeIdentity"/>
/// emesso da <c>LlmJudge</c> riporta la versione usata, per audit e riproducibilità.
/// </summary>
internal static class PromptVersions
{
    /// <summary>Prima versione del prompt: sezioni &lt;rubric&gt;, &lt;subject&gt;, &lt;evidence&gt;.</summary>
    public const string V1 = "v1";
}
