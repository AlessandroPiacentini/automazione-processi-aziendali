namespace GECO.Omni.Judge.Core;

/// <summary>Budget rigido per l'agente investigativo di <c>Judge.Diagnosis</c> (§12).</summary>
public sealed class DiagnosisOptions
{
    /// <summary>Numero massimo di turni dell'agente investigativo prima di una diagnosi parziale.</summary>
    public int MaxTurns { get; set; } = 8;

    /// <summary>Budget massimo di token per l'investigazione prima di una diagnosi parziale.</summary>
    public int MaxTokens { get; set; } = 60_000;
}
