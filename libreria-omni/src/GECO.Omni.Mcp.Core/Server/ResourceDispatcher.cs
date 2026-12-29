using System.Text.Json;
using GECO.Omni.Mcp.Abstractions;

namespace GECO.Omni.Mcp.Core.Server;

/// <summary>Instrada <c>resources/list</c> e <c>resources/read</c> alle <see cref="IMcpServerResourceProvider"/> registrate.</summary>
public sealed class ResourceDispatcher
{
    private readonly IReadOnlyList<IMcpServerResourceProvider> _providers;

    /// <summary>Crea il dispatcher.</summary>
    public ResourceDispatcher(IEnumerable<IMcpServerResourceProvider> providers) => _providers = [.. providers];

    /// <summary>Ci sono fonti di risorse: il server dichiara la capability <c>resources</c>.</summary>
    public bool Any => _providers.Count > 0;

    /// <summary>La risposta a <c>resources/list</c>.</summary>
    public async ValueTask<JsonElement> BuildListResponseAsync(IMcpServerSession session, CancellationToken ct)
    {
        var tutte = new List<McpResourceDescriptor>();
        foreach (var p in _providers)
            tutte.AddRange(await p.ListAsync(session, ct).ConfigureAwait(false));
        return JsonRpcCodec.ToElement(new { resources = tutte });
    }

    /// <summary>La risposta a <c>resources/read</c>; un URI che nessuna fonte riconosce è <c>InvalidParams</c> (risorsa non trovata).</summary>
    public async ValueTask<JsonElement> ReadAsync(JsonElement @params, IMcpServerSession session, CancellationToken ct)
    {
        if (@params.ValueKind != JsonValueKind.Object || !@params.TryGetProperty("uri", out var u) || u.ValueKind != JsonValueKind.String)
            throw McpException.InvalidParams("resources/read: manca 'uri'");
        var uri = u.GetString()!;
        foreach (var p in _providers)
        {
            if (await p.ReadAsync(uri, session, ct).ConfigureAwait(false) is { } contenuti)
                return JsonRpcCodec.ToElement(new { contents = contenuti });
        }

        throw McpException.InvalidParams($"Resource not found: {uri}");
    }
}
