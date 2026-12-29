using System.Globalization;
using System.Text;
using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.Orchestration.Gateway;

/// <summary>
/// Da messaggio del bus a testo per il CEO (doc 07 §5): intestazione con chi parla (nome dell'agente, tenant se non è il personale, id
/// breve del thread) e corpo. Il testo scritto dagli agenti è <b>non fidato</b>: si mostra come testo semplice (nessun markup), ripulito
/// dai caratteri di controllo e dai segreti, e accorciato.
/// </summary>
public sealed class MessageFormatter
{
    /// <summary>Esito con cui il direttore chiude un compito che ha solo passato a un altro: non viene mostrato al CEO.</summary>
    public const string SilentCompletion = "(passato)";

    private readonly ManifestRegistry _registry;
    private readonly GatewayOptions _options;

    /// <summary>Crea il formattatore.</summary>
    public MessageFormatter(ManifestRegistry registry, GatewayOptions options)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>Intestazione: <c>🗓 Assistente Calendario · #a1b2c3</c> (le ultime cifre della trace: servono a <c>/trace</c>) (e <c>🏢 cliente</c> per i tenant clienti).</summary>
    public string Header(BusMessage m, string icon)
    {
        var who = m.From.Kind == AddressKind.Agent
            ? _registry.FindManifest(m.Tenant, m.From.Id!)?.Nome ?? m.From.Id!
            : m.From.Kind == AddressKind.System ? "Sistema" : m.From.ToString();
        var sb = new StringBuilder(icon).Append(' ').Append(Clean(who, 60));
        if (m.Tenant != _options.DefaultTenant)
            sb.Append(" · 🏢 ").Append(Clean(m.Tenant, 40));
        if (m.TraceId is { Length: > 6 } c)
            sb.Append(" · #").Append(c[^6..]);
        return sb.ToString();
    }

    /// <summary>Il testo di un messaggio verso il CEO, intestazione compresa.</summary>
    public string Render(BusMessage m)
    {
        var body = m.Type switch
        {
            MessageType.Notify => Breathe(Text(m.Payload, "testo")),
            MessageType.Ask => AskBody(m),
            MessageType.ApprovalRequest => ApprovalBody(m),
            MessageType.Complete => Breathe(Text(m.Payload, "esito")),
            MessageType.Fail => "Sir, non sono riuscito a portarlo a termine: " + Text(m.Payload, "errore") + (m.Payload.TryGetProperty("recuperabile", out var r) && r.ValueKind == JsonValueKind.True ? " Posso riprovare, se lo desidera." : string.Empty),
            MessageType.Escalate => "Sir, serve una sua decisione: " + Text(m.Payload, "cosa_serve") + "\nMotivo: " + Text(m.Payload, "motivo"),
            MessageType.Progress => Text(m.Payload, "stato"),
            _ => Breathe(Text(m.Payload, "testo")),
        };
        var icon = m.Type switch
        {
            MessageType.Complete => "✅",
            MessageType.Fail => "❌",
            MessageType.Escalate => "🔺",
            MessageType.Ask => "❓",
            MessageType.ApprovalRequest => "🟡",
            MessageType.Notify when Text(m.Payload, "categoria") == "security" => "🛡",
            MessageType.Notify when Text(m.Payload, "categoria") == "alert" => "⚠️",
            _ => "💬",
        };
        return Truncate(Header(m, icon) + "\n" + body);
    }

    /// <summary>Il corpo di una richiesta di approvazione: anteprima dell'agente <b>e</b> argomenti veri.</summary>
    private string ApprovalBody(BusMessage m)
    {
        var sb = new StringBuilder();
        // Prima ciò che decide il CODICE (azione e argomenti veri, interi), poi ciò che racconta l'agente: la descrizione è testo non fidato
        // e può non corrispondere. Gli a capo dell'agente non possono spingere in fondo le righe vere.
        if (m.Payload.ValueKind == JsonValueKind.Object && m.Payload.TryGetProperty("azione", out var action))
        {
            sb.AppendLine($"🔒 Azione: {Clean(Text(action, "tool"), 120)} · rischio {Text(m.Payload, "rischio")}");
            if (action.TryGetProperty("args", out var args))
            {
                var raw = args.GetRawText();
                var shown = SecretRedactor.Redact(args).GetRawText();
                sb.AppendLine("Argomenti: " + Clean(shown, _options.MaxTextLength));
                if (!string.Equals(raw, shown, StringComparison.Ordinal))
                    sb.AppendLine("⚠️ Alcuni valori sono nascosti perché sembrano segreti.");
            }
        }
        // Il testo dell'agente va in fondo, con ogni riga marcata: gli a capo restano (si legge bene) ma non si può spacciare una riga per «Azione:» o «Argomenti:».
        sb.AppendLine().AppendLine("📝 In sintesi (parole dell'agente):");
        foreach (var line in Clean(Text(m.Payload, "anteprima"), 1500).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            sb.Append("│ ").AppendLine(line);
        sb.AppendLine();
        if (m.Decision is { } d)
            sb.AppendLine("💡 Perché: " + Clean(d.Rationale, 400));
        if (m.ExpiresAt is { } e)
            sb.Append("⏳ Attendo il suo via libera entro " + LocalWithDay(e));
        return sb.ToString().TrimEnd();
    }

    private string AskBody(BusMessage m)
    {
        var sb = new StringBuilder(Text(m.Payload, "domanda"));
        if (m.ExpiresAt is { } e)
            sb.Append("\nPuò rispondermi entro " + LocalWithDay(e) + "; altrimenti " + (m.OnExpire switch { ExpiryAction.DefaultAction => "uso «" + Clean(Text(m.Payload, "default"), 80) + "»", ExpiryAction.Escalate => "lo passo al responsabile", _ => "lascio perdere" }) + ".");
        return sb.ToString();
    }

    /// <summary>I dettagli completi di una richiesta di approvazione: gli argomenti esatti, redatti.</summary>
    public string Details(BusMessage request)
    {
        var args = request.Payload.ValueKind == JsonValueKind.Object && request.Payload.TryGetProperty("azione", out var a) && a.TryGetProperty("args", out var x)
            ? SecretRedactor.Redact(x).GetRawText()
            : "{}";
        return Truncate(Header(request, "🔎") + "\nArgomenti esatti che l'agente userà:\n" + args);
    }

    /// <summary>Ora locale del CEO come <c>HH:mm</c>.</summary>
    public string Local(DateTimeOffset t) =>
        TimeZoneInfo.ConvertTime(t, _options.Zone).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>L'orario con il giorno quando non è oggi: «domani alle 16:46», «giovedì alle 09:00».</summary>
    private string LocalWithDay(DateTimeOffset t)
    {
        var local = TimeZoneInfo.ConvertTime(t, _options.Zone);
        var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _options.Zone).Date;
        var days = (local.Date - today).Days;
        var when = days <= 0 ? string.Empty : days == 1 ? "domani " : local.ToString("dddd d MMMM ", new CultureInfo("it-IT"));
        return days <= 0 ? "le " + local.ToString("HH:mm", CultureInfo.InvariantCulture) : when + "alle " + local.ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    private string Text(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? Clean(v.GetString()!, _options.MaxTextLength) : string.Empty;

    /// <summary>Toglie i caratteri di controllo (tranne a capo e tab), redige i segreti, accorcia.</summary>
    public static string Clean(string text, int max)
    {
        var sb = new StringBuilder(Math.Min(text.Length, max));
        foreach (var ch in SecretRedactor.Redact(text))
        {
            // Cc (controllo) e Cf (formato: override bidi, larghezza zero) servono a falsificare ciò che il CEO legge.
            if ((char.IsControl(ch) && ch is not ('\n' or '\t')) || char.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.Format)
                continue;
            sb.Append(ch);
            if (sb.Length >= max)
            {
                sb.Append('…');
                break;
            }
        }
        return sb.ToString();
    }

    private static readonly System.Text.RegularExpressions.Regex SentenceEnd = new(@"(?<=[.!?])\s+(?=[A-ZÀ-Ý«""])", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Un testo lungo scritto tutto di seguito si legge male: se l'agente non ha dato struttura (nessun a capo) lo si spezza in paragrafi di una-due frasi, separati da una riga vuota.
    /// Un testo già strutturato (con a capo) o breve resta com'è.
    /// </summary>
    public static string Breathe(string text)
    {
        if (text.Length < 200 || text.Contains((char)10))
            return text;
        var sentences = SentenceEnd.Split(text);
        if (sentences.Length < 3)
            return text;
        var sb = new StringBuilder();
        var paragraph = 0;
        var count = 0;
        foreach (var sentence in sentences)
        {
            if (count > 0 && (count >= 2 || paragraph + sentence.Length > 220))
            {
                sb.Append((char)10).Append((char)10);
                paragraph = 0;
                count = 0;
            }
            else if (count > 0)
            {
                sb.Append(' ');
            }

            sb.Append(sentence);
            paragraph += sentence.Length;
            count++;
        }

        return sb.ToString();
    }

    private string Truncate(string text) => text.Length <= _options.MaxTextLength ? text : text[.._options.MaxTextLength] + "…";
}
