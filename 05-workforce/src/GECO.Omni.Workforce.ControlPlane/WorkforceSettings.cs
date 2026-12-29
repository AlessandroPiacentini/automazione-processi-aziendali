using System.Globalization;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>
/// La configurazione del control plane (sezione <c>Workforce</c>). I segreti (token del bot) non stanno nei file: arrivano dall'ambiente
/// (<c>Workforce__Telegram__BotToken</c>) e non vengono mai registrati nei log.
/// </summary>
public sealed class WorkforceSettings
{
    /// <summary>Dati del nodo: audit, code, approvazioni, cartelle degli agenti. Default <c>~/.geco-workforce</c>.</summary>
    public string? DataDirectory { get; set; }

    /// <summary>Cartella con <c>agents/</c>, <c>templates/</c> e <c>routing.yaml</c> (i manifest in git). Default: la cartella <c>workforce/</c> del repository.</summary>
    public string? ConfigRoot { get; set; }

    /// <summary>Indirizzo in cui ascolta: <b>solo loopback</b> (l'hook e l'API del bus portano argomenti dei tool e token di turno).</summary>
    public string Listen { get; set; } = "http://127.0.0.1:5199";

    /// <summary>
    /// Rete Tailscale (ADR-015): il control plane ascolta anche sull'indirizzo Tailscale di questa macchina (mai su tutte le interfacce), così i nodi sugli altri dispositivi della tailnet
    /// si collegano senza TLS proprio: il traffico è cifrato da WireGuard.
    /// </summary>
    public TailscaleSettings Tailscale { get; set; } = new();

    /// <summary>Claude Code.</summary>
    public ClaudeSettings Claude { get; set; } = new();

    /// <summary>Telegram.</summary>
    public TelegramSettings Telegram { get; set; } = new();

    /// <summary>Fuso del CEO (id IANA, es. <c>Europe/Zurich</c>).</summary>
    public string TimeZone { get; set; } = "UTC";

    /// <summary>Fascia di Non disturbare, se c'è.</summary>
    public DoNotDisturbSettings? DoNotDisturb { get; set; }

    /// <summary>Server MCP degli agenti oltre a <c>geco-bus</c> (nome → comando).</summary>
    public Dictionary<string, McpServerSettings> McpServers { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Repository su cui lavorano gli agenti di sviluppo (nome logico → percorso). Il manifest nomina il repository per nome (<c>spazio_di_lavoro.repo</c>):
    /// un agente non sceglie mai un percorso. Ogni task riceve un worktree git, mai il repository principale (ADR-013).
    /// </summary>
    public Dictionary<string, string> Repositories { get; set; } = new(StringComparer.Ordinal);

    /// <summary>L'agente che fa da porta d'ingresso del CEO (il direttore generale): capisce ogni messaggio e lo passa a chi se ne occupa. Vuoto = regole per parole chiave e domanda «a chi lo giro?».</summary>
    public string? FrontDoorAgent { get; set; } = "dir.generale";

    /// <summary>
    /// I task nuovi passano dallo Scheduler (nodo adatto, slot, lock) prima che il Runner li esegua. Acceso di default: con un solo nodo (questo PC) assegna tutto al nodo locale e dà in più coda, avvisi e requeue.
    /// </summary>
    public bool UseScheduler { get; set; } = true;

    /// <summary>WhatsApp Business Cloud API per i lead (D-03). Disattivato di default: senza di esso nessun messaggio entra né esce.</summary>
    public WhatsAppSettings WhatsApp { get; set; } = new();

    /// <summary>Self-improvement (doc 11): soglie della pipeline. I cicli girano senza token; eval e shadow usano Claude solo quando c'è una proposta.</summary>
    public GECO.Omni.Workforce.Orchestration.ImprovementOptions Improvement { get; set; } = new();

    /// <summary>Spegne il self-improvement.</summary>
    public bool DisableImprovement { get; set; }

    /// <summary>Limiti delle azioni in uscita (link ammessi, tetto giornaliero…).</summary>
    public GECO.Omni.Workforce.Orchestration.OutboundOptions Outbound { get; set; } = new();

    /// <summary>Riepilogo giornaliero al CEO (cron, nel suo fuso). Vuoto = disattivato. Default: ogni giorno alle 20.</summary>
    public string DailyReportCron { get; set; } = "0 20 * * *";

    /// <summary>Riepilogo settimanale (cron). Vuoto = disattivato. Default: la domenica alle 18.</summary>
    public string WeeklyReportCron { get; set; } = "0 18 * * 0";

    /// <summary>Il nodo che questo processo rappresenta quando <see cref="UseScheduler"/> è attivo.</summary>
    public LocalNodeSettings LocalNode { get; set; } = new();

    /// <summary>Nome con cui gli agenti firmano i commit (default: <c>GECO Workforce (agente)</c>), al posto dell'identità git della macchina.</summary>
    public string? AgentGitName { get; set; }

    /// <summary>Email con cui gli agenti firmano i commit.</summary>
    public string? AgentGitEmail { get; set; }

    /// <summary>Vocali.</summary>
    public VoiceSettings Voice { get; set; } = new();

    /// <summary>Turni di agenti diversi in parallelo.</summary>
    public int MaxConcurrentTurns { get; set; } = 2;

    /// <summary>Percorso di <c>HookRelay</c> (default: <c>tools/hookrelay</c> accanto all'host).</summary>
    public string? HookRelayPath { get; set; }

    /// <summary>Percorso di <c>geco-bus</c> (default: <c>tools/geco-bus</c> accanto all'host).</summary>
    public string? McpBusPath { get; set; }

    /// <summary>
    /// Legge i segreti che stanno in file protetti (il token del bot da <see cref="TelegramSettings.BotTokenFile"/>). Non lancia se il file manca: <see cref="Validate"/> dirà che il token
    /// manca, senza mai riportarne il valore.
    /// </summary>
    public void ResolveSecrets()
    {
        if (!string.IsNullOrWhiteSpace(Telegram.BotToken) || string.IsNullOrWhiteSpace(Telegram.BotTokenFile))
            return;
        try
        {
            if (File.Exists(Telegram.BotTokenFile))
                Telegram.BotToken = File.ReadAllText(Telegram.BotTokenFile).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // il file c'è ma non si legge: il token resta vuoto e Validate lo segnala
        }
    }

    /// <summary>
    /// Se <c>claude</c> non è nel PATH (su questa macchina sta in <c>~/.local/bin</c>) usa il percorso dove si trova davvero: senza, la sonda del nodo non vedrebbe Claude Code e lo Scheduler
    /// riterrebbe ogni task non eseguibile. Un percorso indicato esplicitamente non si tocca.
    /// </summary>
    public void ResolveClaudePath()
    {
        if (!string.Equals(Claude.Path, "claude", StringComparison.Ordinal))
            return;
        var name = OperatingSystem.IsWindows() ? "claude.exe" : "claude";
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            if (File.Exists(System.IO.Path.Combine(dir.Trim('"'), name)))
                return; // è nel PATH: "claude" funziona così
        }
        var local = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", name);
        if (File.Exists(local))
            Claude.Path = local;
    }

    /// <summary>Controlla la configurazione. Gli errori non contengono mai segreti.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (!Uri.TryCreate(Listen, UriKind.Absolute, out var listen) || listen.Scheme != Uri.UriSchemeHttp)
            errors.Add("Workforce:Listen deve essere un URL http (es. http://127.0.0.1:5199).");
        else if (!(listen.IsLoopback || listen.Host is "localhost" or "127.0.0.1" or "[::1]"))
            errors.Add("Workforce:Listen deve essere un indirizzo di loopback: l'hook e il bus portano argomenti dei tool e token di turno, non devono uscire dalla macchina.");
        else if (listen.Port <= 0)
            errors.Add("Workforce:Listen deve indicare una porta fissa (gli agenti la ricevono nella loro configurazione).");

        if (Tailscale.Address is { } tsa && (!System.Net.IPAddress.TryParse(tsa, out var tsIp) || !GECO.Omni.Workforce.Domain.TailnetAddress.IsTailnet(tsIp)))
            errors.Add("Workforce:Tailscale:Address deve essere un indirizzo Tailscale (100.64.0.0/10).");
        if (string.IsNullOrWhiteSpace(Telegram.BotToken))
            errors.Add("Manca il token del bot: impostare la variabile d'ambiente Workforce__Telegram__BotToken o Workforce:Telegram:BotTokenFile.");
        if (Telegram.CeoUserId <= 0)
            errors.Add("Manca Workforce:Telegram:CeoUserId: senza, il bot non saprebbe chi ascoltare (NFR-005).");

        try { _ = ResolveZone(); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { errors.Add($"Workforce:TimeZone sconosciuto: '{TimeZone}'."); }

        if (DoNotDisturb is { } dnd)
        {
            if (!TimeSpan.TryParseExact(dnd.Start, "hh\\:mm", CultureInfo.InvariantCulture, out _) || !TimeSpan.TryParseExact(dnd.End, "hh\\:mm", CultureInfo.InvariantCulture, out _))
                errors.Add("Workforce:DoNotDisturb:Start e End devono essere orari HH:mm.");
        }

        if (MaxConcurrentTurns is < 1 or > 8)
            errors.Add("Workforce:MaxConcurrentTurns deve essere fra 1 e 8 (il piano ha limiti d'uso condivisi).");
        foreach (var (name, server) in McpServers)
        {
            if (string.IsNullOrWhiteSpace(server.Command))
                errors.Add($"Workforce:McpServers:{name}:Command mancante.");
        }
        return errors;
    }

    /// <summary>Il fuso del CEO.</summary>
    public TimeZoneInfo ResolveZone() => TimeZoneInfo.FindSystemTimeZoneById(TimeZone);

    /// <summary>Fascia di Non disturbare come coppia di orari locali.</summary>
    public (TimeSpan Start, TimeSpan End)? ResolveDoNotDisturb() =>
        DoNotDisturb is { } d && TimeSpan.TryParseExact(d.Start, "hh\\:mm", CultureInfo.InvariantCulture, out var s) && TimeSpan.TryParseExact(d.End, "hh\\:mm", CultureInfo.InvariantCulture, out var e) ? (s, e) : null;
}

/// <summary>Claude Code sul nodo.</summary>
public sealed class ClaudeSettings
{
    /// <summary>Percorso di <c>claude</c> (nel PATH dei servizi spesso non c'è: meglio per esteso).</summary>
    public string Path { get; set; } = "claude";

    /// <summary>Modello del classificatore del Router.</summary>
    public string ClassifierModel { get; set; } = "haiku";

    /// <summary>Se falso, non si usa il classificatore: il Router chiede al CEO quando regole e prefissi non decidono.</summary>
    public bool UseClassifier { get; set; } = true;
}

/// <summary>Telegram.</summary>
public sealed class TelegramSettings
{
    /// <summary>Token del bot (segreto: non va in un file di configurazione del repository). Si imposta con la variabile d'ambiente o con <see cref="BotTokenFile"/>.</summary>
    public string? BotToken { get; set; }

    /// <summary>
    /// File con il token del bot (una riga), FUORI dal repository e leggibile solo dall'utente: è il modo per far partire il control plane da solo all'accesso, senza tenere il token
    /// in una variabile d'ambiente di sistema. Vale solo se <see cref="BotToken"/> è vuoto.
    /// </summary>
    public string? BotTokenFile { get; set; }

    /// <summary>Id utente Telegram del CEO: l'unico ascoltato.</summary>
    public long CeoUserId { get; set; }

    /// <summary>Radice della Bot API (default quella di Telegram; i test usano un server locale).</summary>
    public string? ApiBase { get; set; }
}

/// <summary>Non disturbare.</summary>
public sealed class DoNotDisturbSettings
{
    /// <summary>Inizio (HH:mm, ora locale).</summary>
    public string Start { get; set; } = "22:00";

    /// <summary>Fine (HH:mm, ora locale).</summary>
    public string End { get; set; } = "07:00";
}

/// <summary>Un server MCP stdio.</summary>
public sealed class McpServerSettings
{
    /// <summary>Eseguibile.</summary>
    public string Command { get; set; } = string.Empty;

    /// <summary>Argomenti.</summary>
    public List<string> Args { get; set; } = [];

    /// <summary>Variabili d'ambiente.</summary>
    public Dictionary<string, string> Env { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Vocali del CEO.</summary>
public sealed class VoiceSettings
{
    /// <summary>Percorso di <c>ffmpeg</c> (per convertire l'audio di Telegram): senza, i vocali non sono attivi.</summary>
    public string? FfmpegPath { get; set; }

    /// <summary>Modello Whisper (<c>tiny</c>, <c>base</c>, <c>small</c>…).</summary>
    public string WhisperModel { get; set; } = "base";

    /// <summary>Lingua attesa.</summary>
    public string Language { get; set; } = "it";
}

/// <summary>Il nodo locale (Fase 2).</summary>
public sealed class LocalNodeSettings
{
    /// <summary>Id del nodo nei manifest (<c>workforce/nodes/</c>).</summary>
    public string Id { get; set; } = "node.pc-fisso";

    /// <summary>
    /// Capacità che non si possono verificare con un comando (un connettore dell'account, il profilo di Chrome, ffmpeg già noto): le dichiara chi configura il nodo.
    /// Valgono solo se sono anche nel manifest del nodo. <c>claude-code</c> e i repository configurati si verificano da soli.
    /// </summary>
    public List<string> Capabilities { get; set; } = [];
}

/// <summary>Tailscale (ADR-015).</summary>
public sealed class TailscaleSettings
{
    /// <summary>Ascolta anche sull'indirizzo Tailscale.</summary>
    public bool Enabled { get; set; }

    /// <summary>Indirizzo Tailscale di questa macchina (<c>100.x.y.z</c>); se manca si cerca fra le schede attive.</summary>
    public string? Address { get; set; }
}
