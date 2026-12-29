namespace GECO.Omni.Mcp.Abstractions;

/// <summary>
/// Manda una notifica JSON-RPC dal server a un client, sulla sessione indicata.
///
/// <para>
/// <b>Perché è un'astrazione e non il transport.</b> Chi ha una notizia da dare — un tool che ha
/// appena cambiato ciò che il client può vedere — non deve sapere se il client è collegato via
/// HTTP, stdio o in-memory. E i transport che non hanno un canale server→client (stdio in
/// modalità richiesta-risposta) semplicemente non registrano un'implementazione: chi notifica
/// riceve <c>false</c> e prosegue, invece di fallire.
/// </para>
/// </summary>
public interface IMcpSessionNotifier
{
    /// <summary>
    /// Accoda una notifica. Torna <c>false</c> se la sessione non ha un canale aperto: non è un
    /// errore, è l'informazione che il client dovrà accorgersene da sé.
    /// </summary>
    bool Notify(string sessionId, string method, object? parametri = null);
}
