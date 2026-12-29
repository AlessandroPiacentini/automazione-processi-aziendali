namespace GECO.Omni.Mcp.Abstractions;

/// <summary>
/// Una fonte di <b>risorse</b> MCP (<c>resources/list</c>, <c>resources/read</c>): dati che un client legge per contesto, non azioni che invoca. Un server può avere più fonti; ciascuna dice quali risorse offre <i>a quella sessione</i>
/// (chi si collega vede le sue, non quelle di un altro) e legge quelle del proprio spazio di URI. Una fonte che non riconosce un URI restituisce <c>null</c> e passa la mano alla successiva.
/// </summary>
public interface IMcpServerResourceProvider
{
    /// <summary>Le risorse visibili alla sessione.</summary>
    ValueTask<IReadOnlyList<McpResourceDescriptor>> ListAsync(IMcpServerSession session, CancellationToken ct);

    /// <summary>Il contenuto della risorsa; <c>null</c> se l'URI non è di questa fonte (o non è visibile alla sessione).</summary>
    ValueTask<IReadOnlyList<McpResourceContent>?> ReadAsync(string uri, IMcpServerSession session, CancellationToken ct);
}
