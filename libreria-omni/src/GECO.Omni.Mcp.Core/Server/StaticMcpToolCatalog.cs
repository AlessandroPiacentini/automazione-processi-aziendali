using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Core.Server;

/// <summary>
/// Il catalogo per difetto: gli stessi tool per tutti, ignorando la sessione.
///
/// <para>
/// Conserva alla lettera il comportamento che il transport aveva prima che i tool diventassero
/// una funzione della sessione. Chi non registra un catalogo proprio non nota alcuna differenza —
/// ed è il motivo per cui il seam si può introdurre senza toccare i consumatori esistenti.
/// </para>
/// </summary>
public sealed class StaticMcpToolCatalog : IMcpToolCatalog
{
    private readonly IReadOnlyList<IMcpServerTool> _tools;
    private readonly string _revision;

    public StaticMcpToolCatalog(IEnumerable<IMcpServerTool> tools)
    {
        _tools = [.. tools];
        _revision = $"static:{_tools.Count}";
    }

    public ValueTask<IReadOnlyList<IMcpServerTool>> GetToolsAsync(
        IMcpServerSession session, CancellationToken ct) => ValueTask.FromResult(_tools);

    public string GetRevision(IMcpServerSession session) => _revision;
}
