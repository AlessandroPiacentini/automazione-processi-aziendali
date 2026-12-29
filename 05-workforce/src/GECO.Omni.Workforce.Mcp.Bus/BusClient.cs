using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace GECO.Omni.Workforce.Mcp.Bus;

/// <summary>
/// Dove parla <c>geco-bus</c> e con quale token. Vengono dall'ambiente con cui Claude Code avvia il server, scritto dal Provisioner nel
/// <c>mcp.json</c> gestito (fuori dalla cartella dell'agente): l'agente non li sceglie e il suo modello non li vede (ADR-010).
/// </summary>
/// <param name="Endpoint">Radice dell'API del bus, solo <c>http</c> su loopback.</param>
/// <param name="Token">Token di turno.</param>
internal sealed record BusConnection(Uri Endpoint, string Token)
{
    /// <summary>Nome della variabile con l'endpoint.</summary>
    public const string EndpointVariable = "GECO_BUS_ENDPOINT";

    /// <summary>Nome della variabile con il token di turno.</summary>
    public const string TokenVariable = "GECO_BUS_TOKEN";

    /// <summary>Legge la connessione dall'ambiente.</summary>
    /// <exception cref="ArgumentException">Variabile mancante, endpoint non locale o token troppo corto.</exception>
    public static BusConnection FromEnvironment(Func<string, string?> getVariable)
    {
        ArgumentNullException.ThrowIfNull(getVariable);
        var endpoint = getVariable(EndpointVariable);
        var token = getVariable(TokenVariable);
        if (string.IsNullOrWhiteSpace(endpoint))
            throw new ArgumentException($"Manca {EndpointVariable}.");
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException($"Manca {TokenVariable}.");
        return Create(endpoint, token);
    }

    /// <summary>Crea la connessione verificando endpoint e token.</summary>
    public static BusConnection Create(string endpoint, string token)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp || !IsLoopback(uri))
            throw new ArgumentException("L'endpoint del bus deve essere http su loopback: il token non esce dalla macchina.");
        if (token.Length < 32 || token.Any(char.IsWhiteSpace))
            throw new ArgumentException("Token di turno non valido.");
        var normalized = uri.AbsoluteUri.EndsWith('/') ? uri : new Uri(uri.AbsoluteUri + "/");
        return new BusConnection(normalized, token);
    }

    private static bool IsLoopback(Uri uri) =>
        uri.IsLoopback || uri.Host is "localhost" or "127.0.0.1" or "[::1]";
}

/// <summary>Esito di una chiamata all'API del bus.</summary>
/// <param name="Ok">Vero se il bus ha eseguito il tool.</param>
/// <param name="Text">Cosa mostrare al modello: il risultato, o il motivo del rifiuto.</param>
internal sealed record BusCallResult(bool Ok, string Text);

/// <summary>Il client dell'API del bus (<c>POST tools/&lt;nome&gt;</c> con <c>Authorization: Bearer</c>). Mai un'eccezione verso il chiamante.</summary>
internal sealed class BusClient
{
    /// <summary>Dimensione massima degli argomenti inoltrati.</summary>
    public const int MaxArgumentBytes = 64 * 1024;

    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);

    // Build e test di un repository vero durano minuti: la verifica non deve scadere come una chiamata qualunque.
    private static readonly TimeSpan VerificationTimeout = TimeSpan.FromMinutes(25);

    private readonly HttpClient _http;
    private readonly BusConnection _connection;

    public BusClient(HttpClient http, BusConnection connection)
    {
        _http = http;
        _connection = connection;
    }

    public async Task<BusCallResult> CallAsync(string tool, JsonElement arguments, CancellationToken ct)
    {
        var body = arguments.ValueKind == JsonValueKind.Undefined ? "{}" : arguments.GetRawText();
        if (Encoding.UTF8.GetByteCount(body) > MaxArgumentBytes)
            return new BusCallResult(false, "Argomenti troppo grandi.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(tool == "run_verification" ? VerificationTimeout : CallTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_connection.Endpoint, "tools/" + Uri.EscapeDataString(tool)))
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _connection.Token);

            using var response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new BusCallResult(false, "Il bus non riconosce questo turno (token scaduto o revocato).");
            return Parse(text, response.IsSuccessStatusCode);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new BusCallResult(false, "Il bus non ha risposto in tempo.");
        }
        catch (HttpRequestException)
        {
            return new BusCallResult(false, "Il bus non è raggiungibile.");
        }
    }

    private static BusCallResult Parse(string text, bool httpOk)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new BusCallResult(false, "Risposta del bus non valida.");
            var ok = root.TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True;
            var message = root.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            return new BusCallResult(ok && httpOk, message ?? (ok ? "ok" : "Richiesta rifiutata."));
        }
        catch (JsonException)
        {
            return new BusCallResult(false, "Risposta del bus non valida.");
        }
    }
}
