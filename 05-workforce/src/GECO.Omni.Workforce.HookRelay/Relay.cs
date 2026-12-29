using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.HookRelay;

/// <summary>
/// Il relay dell'hook: legge il payload da stdin, lo inoltra con un POST all'endpoint, e scrive su stdout la risposta.
/// Claude Code tratta l'exit code 2 come «blocca la tool call e mostra stderr all'agente»: il relay esce con 2 a <b>ogni</b>
/// errore (argomenti, endpoint non locale, endpoint giù, timeout, risposta non 200, risposta inattesa). Fail-closed.
/// </summary>
internal static class Relay
{
    /// <summary>Exit code che blocca la tool call.</summary>
    public const int Block = 2;

    /// <summary>Exit code con la risposta dell'endpoint su stdout.</summary>
    public const int Relayed = 0;

    private const int MaxBytes = 1024 * 1024;

    public static async Task<int> RunAsync(string[] args, Stream stdin, TextWriter stdout, TextWriter stderr, HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        if (args.Length != 1 || !Uri.TryCreate(args[0], UriKind.Absolute, out var endpoint))
            return Fail(stderr, "uso: GECO.Omni.Workforce.HookRelay <endpoint http locale>");
        if (endpoint.Scheme != Uri.UriSchemeHttp || !IsLocalOrTailnet(endpoint))
            return Fail(stderr, $"endpoint non locale rifiutato: {endpoint.GetLeftPart(UriPartial.Authority)}"); // mai la query: contiene il token del turno

        byte[] payload;
        try
        {
            payload = await ReadAllAsync(stdin);
        }
        catch (InvalidDataException ex)
        {
            return Fail(stderr, ex.Message);
        }

        payload = WithResolvedPaths(payload);

        using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = timeout ?? TimeSpan.FromSeconds(6); // < 9 s del comando e < 15 s dell'hook (ClaudeCodeManagedSettings)
        string body;
        try
        {
            using var content = new ByteArrayContent(payload);
            content.Headers.ContentType = new("application/json");
            using var response = await http.PostAsync(endpoint, content);
            if (response.StatusCode != HttpStatusCode.OK)
                return Fail(stderr, $"PolicyEngine ha risposto {(int)response.StatusCode}");
            body = await response.Content.ReadAsStringAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return Fail(stderr, $"PolicyEngine non raggiungibile ({ex.GetType().Name})");
        }

        if (!IsAcceptable(body))
            return Fail(stderr, "risposta del PolicyEngine non riconosciuta");

        await stdout.WriteAsync(body);
        await stdout.FlushAsync();
        return Relayed;
    }

    /// <summary>
    /// Le sole risposte ammesse: <c>{}</c> (decidono i permessi statici) o una negazione <c>PreToolUse</c>. Un <c>allow</c> o un
    /// <c>ask</c> non arrivano mai dall'endpoint di Workforce: se arrivano, qualcosa è sbagliato, e il relay blocca.
    /// </summary>
    /// <summary>I campi della richiesta di un tool che sono percorsi di file.</summary>
    private static readonly string[] PathFields = ["file_path", "path", "notebook_path"];

    /// <summary>
    /// Il relay gira sul nodo, dove sta il vero file system: risolve i link simbolici dei percorsi della tool call e allega dove puntano <b>davvero</b> (<c>geco_resolved_paths</c>).
    /// Il control plane, che sul nodo non vede nulla, li usa solo per restringere (ADR-013, ADR-014). Se qualcosa non torna il payload parte com'era: è l'informazione in meno, mai in più.
    /// </summary>
    internal static byte[] WithResolvedPaths(byte[] payload)
    {
        try
        {
            if (JsonNode.Parse(payload) is not JsonObject root || root["tool_input"] is not JsonObject input)
                return payload;
            var cwd = root["cwd"]?.GetValue<string>();
            var resolved = new JsonObject();
            foreach (var field in PathFields)
            {
                if (input[field] is JsonValue value && value.TryGetValue<string>(out var path) && !string.IsNullOrWhiteSpace(path)
                    && WorkspacePaths.Canonicalize(path, cwd) is { } real)
                    resolved[field] = real;
            }
            if (resolved.Count == 0)
                return payload;
            root["geco_resolved_paths"] = resolved;
            return JsonSerializer.SerializeToUtf8Bytes(root);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return payload;
        }
    }

    internal static bool IsAcceptable(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;
            if (!root.EnumerateObject().Any())
                return true;
            if (root.EnumerateObject().Count() != 1 || !root.TryGetProperty("hookSpecificOutput", out var o) || o.ValueKind != JsonValueKind.Object)
                return false;
            return Str(o, "hookEventName") == "PreToolUse" && Str(o, "permissionDecision") == "deny";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // http solo dove non viaggia in chiaro: loopback, oppure la rete Tailscale (cifrata da WireGuard, ADR-015): 100.64.0.0/10, fd7a:115c:a1e0::/48, nomi *.ts.net.
    private static bool IsLocalOrTailnet(Uri endpoint)
    {
        if (endpoint.IsLoopback)
            return endpoint.Host == "127.0.0.1" || endpoint.Host == "[::1]" || endpoint.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
        if (IPAddress.TryParse(endpoint.Host.Trim('[', ']'), out var ip))
        {
            var b = ip.GetAddressBytes();
            return ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                ? b[0] == 100 && (b[1] & 0xC0) == 0x40
                : ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 && b[0] == 0xfd && b[1] == 0x7a && b[2] == 0x11 && b[3] == 0x5c && b[4] == 0xa1 && b[5] == 0xe0;
        }
        return endpoint.Host.EndsWith(".ts.net", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<byte[]> ReadAllAsync(Stream stdin)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stdin.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
                throw new InvalidDataException("payload dell'hook troppo grande");
            buffer.Write(chunk, 0, read);
        }

        if (buffer.Length == 0)
            throw new InvalidDataException("payload dell'hook vuoto");
        return buffer.ToArray();
    }

    private static int Fail(TextWriter stderr, string reason)
    {
        stderr.Write("GECO.Workforce: tool call bloccata — " + reason);
        stderr.Flush();
        return Block;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
