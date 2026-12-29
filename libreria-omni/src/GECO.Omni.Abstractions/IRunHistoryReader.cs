namespace GECO.Omni.Abstractions;

/// <summary>
/// Astrazione per leggere la cronologia degli eventi di un run agentico da uno store esterno.
/// <para>
/// Usata da <see cref="AgentOrchestrator"/> come fallback quando lo snapshot in-memory non è
/// disponibile (es. Worker riavviato) per ricostruire il contesto tramite text-prepend prima
/// di avviare un nuovo RunStreamingAsync.
/// </para>
/// </summary>
public interface IRunHistoryReader
{
    Task<IReadOnlyList<RunHistoryEntry>> GetHistoryAsync(string traceId, CancellationToken ct = default);
}

/// <summary>Entry nella cronologia di un run agentico, indipendente dall'entity di persistenza.</summary>
public sealed record RunHistoryEntry(
    string Kind,
    string? ToolName,
    string? ArgsJson,
    string? ResultJson,
    string? TextContent,
    DateTimeOffset OccurredAt);
