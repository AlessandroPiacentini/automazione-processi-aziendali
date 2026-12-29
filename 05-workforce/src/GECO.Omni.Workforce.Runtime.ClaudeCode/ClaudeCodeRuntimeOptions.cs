namespace GECO.Omni.Workforce.Runtime.ClaudeCode;

/// <summary>Configurazione del runtime Claude Code su un nodo.</summary>
public sealed record ClaudeCodeRuntimeOptions
{
    /// <summary>
    /// Percorso del binario <c>claude</c>. Su Windows l'installer nativo lo mette in <c>%USERPROFILE%\.local\bin</c>, che può
    /// non essere nel PATH del servizio: il Node Agent lo configura per esteso.
    /// </summary>
    public string ClaudePath { get; init; } = "claude";

    /// <summary>Nome del file dei settings gestiti dentro <see cref="AgentRunRequest.ManagedConfigDirectory"/>.</summary>
    public string SettingsFileName { get; init; } = "settings.json";

    /// <summary>Nome del file dei server MCP gestiti dentro <see cref="AgentRunRequest.ManagedConfigDirectory"/>.</summary>
    public string McpConfigFileName { get; init; } = "mcp.json";
}
