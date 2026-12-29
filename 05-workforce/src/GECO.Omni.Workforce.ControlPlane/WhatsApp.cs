using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GECO.Omni.Workforce.Orchestration;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>Un messaggio di testo in arrivo da WhatsApp.</summary>
/// <param name="MessageId">Id del messaggio su WhatsApp.</param>
/// <param name="From">Numero del mittente (solo cifre).</param>
/// <param name="Text">Il testo, grezzo e non fidato.</param>
public sealed record WhatsAppInbound(string MessageId, string From, string Text);

/// <summary>Il webhook di WhatsApp Business Cloud API: verifica della firma e lettura dei messaggi (D-03).</summary>
public static class WhatsAppWebhook
{
    /// <summary>Verifica l'intestazione <c>X-Hub-Signature-256</c> (HMAC-SHA256 del corpo con il segreto dell'app). Confronto a tempo costante.</summary>
    public static bool VerifySignature(string appSecret, ReadOnlySpan<byte> body, string? header)
    {
        if (string.IsNullOrEmpty(appSecret) || header is null || !header.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase))
            return false;
        byte[] presented;
        try
        {
            presented = Convert.FromHexString(header.AsSpan(7));
        }
        catch (FormatException)
        {
            return false;
        }
        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(appSecret), body);
        return CryptographicOperations.FixedTimeEquals(expected, presented);
    }

    /// <summary>I messaggi di testo del payload. Ignora stati di consegna, media e ogni altro tipo; un JSON malformato non produce nulla.</summary>
    public static IReadOnlyList<WhatsAppInbound> Parse(string json)
    {
        var list = new List<WhatsAppInbound>();
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("entry", out var entries) || entries.ValueKind != JsonValueKind.Array)
                return list;
            foreach (var entry in entries.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("changes", out var changes) || changes.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var change in changes.EnumerateArray())
                {
                    if (change.ValueKind != JsonValueKind.Object || !change.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array)
                        continue;
                    foreach (var m in messages.EnumerateArray())
                    {
                        if (m.ValueKind != JsonValueKind.Object || Str(m, "type") != "text" || !m.TryGetProperty("text", out var text) || Str(text, "body") is not { Length: > 0 } body || Str(m, "id") is not { Length: > 0 } id || Str(m, "from") is not { } from)
                            continue;
                        var phone = NormalizePhone(from);
                        if (phone.Length >= 8)
                            list.Add(new WhatsAppInbound(id, phone, body));
                    }
                }
            }
        }
        catch (JsonException)
        {
            return [];
        }
        return list;
    }

    /// <summary>Solo le cifre, senza il prefisso internazionale <c>00</c>.</summary>
    public static string NormalizePhone(string phone)
    {
        var digits = new string(phone.Where(char.IsAsciiDigit).ToArray());
        return digits.StartsWith("00", StringComparison.Ordinal) ? digits[2..] : digits;
    }

    private static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>Invia messaggi con l'API Cloud di WhatsApp Business. Il token sta in un file con permessi ristretti, mai nella configurazione.</summary>
public sealed class WhatsAppCloudClient : IWhatsAppSender
{
    private readonly HttpClient _http;
    private readonly string _phoneNumberId;
    private readonly string _accessToken;

    /// <summary>Crea il client.</summary>
    public WhatsAppCloudClient(HttpClient http, string phoneNumberId, string accessToken)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        ArgumentException.ThrowIfNullOrWhiteSpace(phoneNumberId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        _phoneNumberId = phoneNumberId;
        _accessToken = accessToken;
    }

    /// <inheritdoc />
    public async ValueTask SendTextAsync(string phone, string text, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_phoneNumberId}/messages")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { messaging_product = "whatsapp", to = WhatsAppWebhook.NormalizePhone(phone), type = "text", text = new { body = text, preview_url = false } }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"WhatsApp ha risposto {(int)response.StatusCode}.");
    }
}

/// <summary>Mittente di ripiego: nessun canale configurato, quindi nessun invio (fail closed).</summary>
public sealed class DisabledOutbound : IWhatsAppSender, ISocialPublisher, ICrmClient
{
    private const string Reason = "Il canale non è configurato su questo nodo.";

    /// <inheritdoc />
    public ValueTask SendTextAsync(string phone, string text, CancellationToken ct = default) => throw new InvalidOperationException(Reason);

    /// <inheritdoc />
    public ValueTask ReplyAsync(string platform, string targetId, string text, CancellationToken ct = default) => throw new InvalidOperationException(Reason);

    /// <inheritdoc />
    public ValueTask PostAsync(string platform, string text, CancellationToken ct = default) => throw new InvalidOperationException(Reason);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<Lead>> NewLeadsAsync(string tenant, DateTimeOffset since, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<Lead>>([]);

    /// <inheritdoc />
    public ValueTask<Lead?> GetLeadAsync(string tenant, string leadId, CancellationToken ct = default) => ValueTask.FromResult<Lead?>(null);

    /// <inheritdoc />
    public ValueTask<Lead?> FindByPhoneAsync(string tenant, string phone, CancellationToken ct = default) => ValueTask.FromResult<Lead?>(null);

    /// <inheritdoc />
    public ValueTask UpdateLeadAsync(string tenant, string leadId, string stage, string? note, CancellationToken ct = default) => throw new InvalidOperationException(Reason);
}

/// <summary>Il lato HTTP dei messaggi in arrivo: firma verificata, solo i numeri dei lead del CRM, tutto il resto scartato.</summary>
public sealed class WhatsAppInboundHandler
{
    private const int MaxBodyBytes = 256 * 1024;

    private readonly string _appSecret;
    private readonly string _verifyToken;
    private readonly string _tenant;
    private readonly string _targetAgent;
    private readonly ICrmClient _crm;
    private readonly ExternalEventPipeline _pipeline;
    private readonly IWorkforceAudit _audit;

    /// <summary>Compone il gestore.</summary>
    public WhatsAppInboundHandler(string appSecret, string verifyToken, string tenant, string targetAgent, ICrmClient crm, ExternalEventPipeline pipeline, IWorkforceAudit audit)
    {
        _appSecret = appSecret;
        _verifyToken = verifyToken;
        _tenant = tenant;
        _targetAgent = targetAgent;
        _crm = crm;
        _pipeline = pipeline;
        _audit = audit;
    }

    /// <summary>La verifica dell'endpoint richiesta da Meta: restituisce la challenge se il token coincide.</summary>
    public string? Verify(string? mode, string? token, string? challenge) =>
        mode == "subscribe" && token is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(_verifyToken)) ? challenge : null;

    /// <summary>Elabora una consegna. Restituisce 200 se accettata, 401 se la firma non torna, 413 se troppo grande.</summary>
    public async Task<int> HandleAsync(byte[] body, string? signature, CancellationToken ct)
    {
        if (body.Length > MaxBodyBytes)
            return 413;
        if (!WhatsAppWebhook.VerifySignature(_appSecret, body, signature))
        {
            await _audit.AppendAsync(new WorkforceAuditEvent(_tenant, "system:whatsapp", AuditEventTypes.SecurityAlert, "webhook", "firma_non_valida", Outcome: "denied"), ct).ConfigureAwait(false);
            return 401;
        }
        foreach (var message in WhatsAppWebhook.Parse(Encoding.UTF8.GetString(body)))
        {
            var lead = await _crm.FindByPhoneAsync(_tenant, message.From, ct).ConfigureAwait(false);
            if (lead is null)
            {
                // Un numero che non è un lead del CRM non arriva a nessun agente.
                await _audit.AppendAsync(new WorkforceAuditEvent(_tenant, "system:whatsapp", AuditEventTypes.SecurityAlert, "webhook", "mittente_sconosciuto", Outcome: "dropped"), ct).ConfigureAwait(false);
                continue;
            }
            await _pipeline.IngestAsync(new ExternalEventPipeline.Event(_tenant, "collector.whatsapp", "lead_message", message.MessageId, message.Text, _targetAgent, Reference: lead.Id), ct).ConfigureAwait(false);
        }
        return 200;
    }
}
