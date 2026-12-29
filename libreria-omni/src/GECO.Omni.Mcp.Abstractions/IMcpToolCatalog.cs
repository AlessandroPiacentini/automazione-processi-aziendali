namespace GECO.Omni.Mcp.Abstractions;

/// <summary>
/// Quali tool vede un client.
///
/// <para>
/// <b>Perché per sessione e non per server.</b> Un server può servire contesti diversi a client
/// diversi sullo stesso endpoint: due sessioni collegate alla stessa porta possono lavorare su
/// sistemi distinti, e mostrare a entrambe l'unione dei tool significherebbe consegnare a
/// ciascuna gli strumenti — e il vocabolario di dominio — dell'altra.
/// </para>
///
/// <para>
/// Il transport non deve sapere <i>perché</i> due sessioni vedono cose diverse: prende una
/// sessione, riceve dei tool. Tutto ciò che decide quella differenza sta altrove.
/// </para>
/// </summary>
public interface IMcpToolCatalog
{
    ValueTask<IReadOnlyList<IMcpServerTool>> GetToolsAsync(
        IMcpServerSession session, CancellationToken ct);

    /// <summary>
    /// Cambia quando l'insieme dei tool di questa sessione cambia. Opaco: il transport lo
    /// confronta e basta, per decidere se avvisare il client che la lista non è più quella.
    /// </summary>
    string GetRevision(IMcpServerSession session);
}
