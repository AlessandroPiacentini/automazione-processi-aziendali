using System.Diagnostics;
using System.Text;
using System.Text.Json;
using GECO.Omni.Audio.Whisper;
using GECO.Omni.Workforce.Audit;
using System.Net;
using System.Security.Cryptography;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Gateway.Telegram;
using GECO.Omni.Workforce.NodeAgent;
using GECO.Omni.Workforce.Orchestration;
using GECO.Omni.Workforce.Orchestration.Gateway;
using GECO.Omni.Workforce.Policy;
using GECO.Omni.Workforce.Provisioning;
using GECO.Omni.Workforce.Registry;
using GECO.Omni.Workforce.Runtime.ClaudeCode;
using GECO.Omni.Workforce.Scheduling;
using GECO.Omni.Workforce.Storage.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>Cosa si può sostituire nella composizione (nei test: runtime, canale, orologio, classificatore).</summary>
public sealed class ControlPlaneOverrides
{
    /// <summary>Runtime degli agenti al posto di Claude Code.</summary>
    public IAgentRuntime? Runtime { get; init; }

    /// <summary>Classificatore al posto di Haiku (<c>null</c> = quello delle impostazioni).</summary>
    public IIntentClassifier? Classifier { get; init; }

    /// <summary>Se vero non parte nulla in background: si pilotano a mano Runner, Pump, scadenze (test).</summary>
    public bool DisableBackgroundLoops { get; init; }

    /// <summary>Orologio.</summary>
    public TimeProvider? Time { get; init; }

    /// <summary>Se vero non si verifica <c>claude --version</c> all'avvio (test).</summary>
    public bool SkipClaudeCheck { get; init; }

    /// <summary>Provider dei worktree al posto di quello su git (test).</summary>
    public IWorkspaceProvider? Workspaces { get; init; }

    /// <summary>Invio del Wake-on-LAN al posto del pacchetto UDP vero (test).</summary>
    public IWakeSender? WakeSender { get; init; }

    /// <summary>Sostituisce git per le verifiche e i merge dei reparti (test).</summary>
    public IGitOps? Git { get; init; }

    /// <summary>Sostituisce il lettore in quarantena (test).</summary>
    public IQuarantineModel? Quarantine { get; init; }

    /// <summary>Sostituisce il CRM (test o connettore vero).</summary>
    public ICrmClient? Crm { get; init; }

    /// <summary>Sostituisce l'invio WhatsApp (test).</summary>
    public IWhatsAppSender? WhatsAppSender { get; init; }

    /// <summary>Sostituisce la pubblicazione social (test o API vere).</summary>
    public ISocialPublisher? Social { get; init; }

    /// <summary>Sostituisce la sandbox del self-improvement (test).</summary>
    public IAgentSandbox? Sandbox { get; init; }

    /// <summary>Sostituisce il giudice del self-improvement (test).</summary>
    public IJudge? Judge { get; init; }

    /// <summary>Sostituisce l'esecutore di build e test dei reparti (test).</summary>
    public IVerificationRunner? Verification { get; init; }

    /// <summary>Ascolta su questo indirizzo invece di quello delle impostazioni (porta 0 nei test).</summary>
    public string? ListenOverride { get; init; }
}

/// <summary>I componenti composti, per i test e per gli endpoint.</summary>
public sealed class ControlPlaneParts
{
    /// <summary>Organizzazione caricata.</summary>
    public required LoadedOrganization Organization { get; init; }

    /// <summary>Audit.</summary>
    public required SqliteWorkforceAudit Audit { get; init; }

    /// <summary>Bus.</summary>
    public required SqliteAgentBus Bus { get; init; }

    /// <summary>PolicyEngine.</summary>
    public required PolicyEngine Policy { get; init; }

    /// <summary>Sessioni.</summary>
    public required InMemoryAgentSessionRegistry Sessions { get; init; }

    /// <summary>Servizio dei tool del bus.</summary>
    public required BusToolService BusTools { get; init; }

    /// <summary>Runner.</summary>
    public required AgentTaskRunner Runner { get; init; }

    /// <summary>Riepiloghi giornaliero e settimanale al CEO (null se disattivati).</summary>
    public ReportScheduler? Reports { get; init; }

    /// <summary>La quarantena dei contenuti esterni.</summary>
    public required QuarantineService Quarantine { get; init; }

    /// <summary>La pipeline dei collector (contenuto esterno → quarantena → agente).</summary>
    public required ExternalEventPipeline ExternalEvents { get; init; }

    /// <summary>Le azioni in uscita (WhatsApp, social, call).</summary>
    public required OutboundService Outbound { get; init; }

    /// <summary>Il gestore dei messaggi WhatsApp in arrivo (null se il canale non è attivo).</summary>
    public WhatsAppInboundHandler? WhatsAppInbound { get; init; }

    /// <summary>Il servizio dei reparti di sviluppo (work item, verifiche, merge).</summary>
    public required DevelopmentService Development { get; init; }

    /// <summary>La pipeline di self-improvement (null se spenta).</summary>
    public ImprovementService? Improvement { get; init; }

    /// <summary>Ciclo di vita degli agenti (assunzioni e stati, solo il CEO).</summary>
    public required AgentLifecycle Lifecycle { get; init; }

    /// <summary>Trigger a orario degli agenti.</summary>
    public required CronTriggerService Triggers { get; init; }

    /// <summary>Gateway verso il CEO.</summary>
    public required CeoGateway Gateway { get; init; }

    /// <summary>Pump verso il CEO.</summary>
    public required OutboundPump Pump { get; init; }

    /// <summary>Scadenze.</summary>
    public required ExpiryWorker Expiry { get; init; }

    /// <summary>Kill switch.</summary>
    public required FilePauseSwitch Pause { get; init; }

    /// <summary>Approvazioni.</summary>
    public required SqliteApprovalStore Approvals { get; init; }

    /// <summary>Budget.</summary>
    public required SqliteBudgetLedger Budget { get; init; }

    /// <summary>Ricezione da Telegram.</summary>
    public required TelegramPoller Poller { get; init; }

    /// <summary>Indirizzo su cui ascolta (loopback).</summary>
    public required Uri Listen { get; init; }

    /// <summary>L'indirizzo con cui i nodi remoti raggiungono il control plane: quello Tailscale se attivo (ADR-015), altrimenti <see cref="Listen"/>.</summary>
    public required Uri PublicUri { get; init; }

    /// <summary>Nodi, Scheduler e chiavi (Fase 2, ADR-012).</summary>
    public required NodeApi Nodes { get; init; }
}

/// <summary>
/// La composizione del control plane (ADR-010): tutto ciò che vive nel processo, e i due endpoint su loopback che Claude Code
/// raggiunge — l'hook <c>PreToolUse</c> (<c>POST /hooks/pre-tool-use</c>) e l'API del bus (<c>POST /bus/tools/{tool}</c>, con il token di turno).
/// Fail-fast: configurazione o organizzazione non valide, eseguibili mancanti o <c>claude</c> assente impediscono l'avvio con un
/// messaggio chiaro (mai con un segreto).
/// </summary>
public static class ControlPlaneApp
{
    /// <summary>Costruisce l'applicazione (non la avvia).</summary>
    /// <exception cref="ControlPlaneStartupException">Qualcosa impedisce l'avvio.</exception>
    public static WebApplication Build(WorkforceSettings settings, ControlPlaneOverrides? overrides = null, string[]? args = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        overrides ??= new ControlPlaneOverrides();

        var errors = settings.Validate().ToList();
        if (errors.Count > 0)
            throw new ControlPlaneStartupException(errors);

        var time = overrides.Time ?? TimeProvider.System;
        var data = Path.GetFullPath(settings.DataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".geco-workforce"));
        var configRoot = ResolveConfigRoot(settings);
        var appBase = AppContext.BaseDirectory;
        var relay = settings.HookRelayPath ?? ToolPath(appBase, "hookrelay", "GECO.Omni.Workforce.HookRelay");
        var busExe = settings.McpBusPath ?? ToolPath(appBase, "geco-bus", "GECO.Omni.Workforce.Mcp.Bus");

        LoadedOrganization organization;
        IReadOnlyList<RoutingRule> rules;
        try
        {
            organization = OrganizationLoader.Load(Path.Combine(configRoot, "agents"));
            rules = RoutingRulesLoader.Load(Path.Combine(configRoot, "routing.yaml"));
        }
        catch (OrganizationException ex)
        {
            throw new ControlPlaneStartupException(ex.Errors);
        }
        catch (FormatException ex)
        {
            throw new ControlPlaneStartupException([ex.Message]);
        }

        var listen = new Uri(overrides.ListenOverride ?? settings.Listen);
        // Tailscale (ADR-015): si ascolta ANCHE sull'indirizzo Tailscale di questa macchina, mai su tutte le interfacce. Il traffico della tailnet è cifrato da WireGuard.
        IPAddress? tailnet = null;
        var publicUri = listen;
        if (settings.Tailscale.Enabled)
        {
            tailnet = settings.Tailscale.Address is { } configured ? IPAddress.Parse(configured) : TailnetAddress.FindLocal();
            if (tailnet is null)
                throw new ControlPlaneStartupException(["Workforce:Tailscale:Enabled, ma su questa macchina non c'è un indirizzo Tailscale attivo: avviare Tailscale o indicare Workforce:Tailscale:Address."]);
            publicUri = new Uri($"http://{tailnet}:{listen.Port}");
        }
        var zone = settings.ResolveZone();
        var dnd = settings.ResolveDoNotDisturb();
        var gatewayOptions = new GatewayOptions
        {
            CeoChannelUserId = settings.Telegram.CeoUserId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Zone = zone,
            FrontDoorAgent = string.IsNullOrWhiteSpace(settings.FrontDoorAgent) ? null : settings.FrontDoorAgent,
            DoNotDisturbStart = dnd?.Start,
            DoNotDisturbEnd = dnd?.End,
        };

        Directory.CreateDirectory(data);
        // I componenti nascono prima dell'host: il loro logger lo si crea qui, con gli stessi filtri (il client HTTP non deve mai scrivere l'URL, che contiene il token).
        var loggerFactory = LoggerFactory.Create(b => b
            .AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; })
            .AddFilter("System.Net.Http", LogLevel.Warning)
            .AddFilter("Microsoft.AspNetCore", LogLevel.Warning));
        var builder = WebApplication.CreateSlimBuilder(args ?? []);
        if (tailnet is null)
            builder.WebHost.UseUrls(listen.GetLeftPart(UriPartial.Authority));
        else
            builder.WebHost.UseUrls(listen.GetLeftPart(UriPartial.Authority), publicUri.GetLeftPart(UriPartial.Authority));
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; });
        // L'URL della Bot API contiene il token: i log del client HTTP di default lo mostrerebbero.
        builder.Logging.AddFilter("System.Net.Http", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        // ── stato ──
        var audit = new SqliteWorkforceAudit(Path.Combine(data, "audit"), time);
        var sessions = new InMemoryAgentSessionRegistry();
        var pause = new FilePauseSwitch(Path.Combine(data, "pause.json"));
        var budget = new SqliteBudgetLedger(Path.Combine(data, "state", "budget.db"), zone);
        var approvals = new SqliteApprovalStore(Path.Combine(data, "state", "approvals.db"));
        var threads = new SqliteThreadSessions(Path.Combine(data, "state", "threads.db"));
        var channelMap = new SqliteChannelMessageMap(Path.Combine(data, "state", "channel.db"));
        var registry = organization.Registry;
        var bus = new SqliteAgentBus(Path.Combine(data, "state", "bus.db"), new MessagePolicy(registry, new TenantWorkGate(new TenantStore(Path.Combine(data, "org", "tenants")))), audit, time);
        var policy = new PolicyEngine(registry, organization.Catalog, approvals, budget, audit, sessions, time, pause: pause);
        var outcomes = new TaskOutcomeTracker();
        // Organizzazione viva (ADR-016): gli agenti assunti e i cambi di stato stanno in una cartella di dati, sopra i manifest in git. Solo il CEO li cambia (ORG-7).
        var lifecycle = new AgentLifecycle(registry, organization.Catalog, Path.Combine(data, "org"), audit, time);
        try { lifecycle.Load(); }
        catch (OrganizationException ex) { throw new ControlPlaneStartupException(ex.Errors); }
        var reports = string.IsNullOrWhiteSpace(settings.DailyReportCron) ? null
            : new ReportScheduler(new DigestBuilder(audit, zone), bus, "personale", settings.DailyReportCron, settings.WeeklyReportCron, zone, time, lifecycle.Tenants, Path.Combine(data, "reports"));
        var drafts = new HiringDrafts(Path.Combine(data, "org", "drafts"), time);
        var workItems = new SqliteWorkItemStore(Path.Combine(data, "state", "workitems.db"));
        var git = new GitCli();
        var development = new DevelopmentService(lifecycle.Tenants, workItems, overrides.Git ?? git, overrides.Verification ?? new ProcessVerificationRunner(git), registry, approvals, audit, time);
        // ── marketing e vendite (Fase 5): quarantena, collector, azioni in uscita ──
        var disabledOutbound = new DisabledOutbound();
        var crm = overrides.Crm ?? disabledOutbound;
        IWhatsAppSender whatsappSender = overrides.WhatsAppSender ?? disabledOutbound;
        var whatsAppSecrets = settings.WhatsApp.Enabled ? WhatsAppSecrets.Read(settings.WhatsApp) : null;
        if (overrides.WhatsAppSender is null && whatsAppSecrets is not null)
            whatsappSender = new WhatsAppCloudClient(new HttpClient { BaseAddress = new Uri(settings.WhatsApp.ApiBase), Timeout = TimeSpan.FromSeconds(30) }, settings.WhatsApp.PhoneNumberId!, whatsAppSecrets.AccessToken);
        var references = new SqliteReferenceStore(Path.Combine(data, "state", "references.db"));
        var quarantineModel = overrides.Quarantine ?? new ClaudeQuarantineModel(new ClaudeCodeRuntimeOptions { ClaudePath = settings.Claude.Path }, Path.Combine(data, "quarantine"));
        var quarantine = new QuarantineService(quarantineModel, audit);
        var externalPipeline = new ExternalEventPipeline(quarantine, bus, references, registry, time);
        var outbound = new OutboundService(crm, whatsappSender, overrides.Social ?? disabledOutbound, references, approvals, registry, bus, audit, settings.Outbound, time, audit);
        var whatsAppInbound = whatsAppSecrets is null ? null
            : new WhatsAppInboundHandler(whatsAppSecrets.AppSecret, whatsAppSecrets.VerifyToken, settings.WhatsApp.Tenant, settings.WhatsApp.TargetAgent, crm, externalPipeline, audit);
        var busTools = new BusToolService(policy, policy, bus, registry, approvals, outcomes, time, lifecycle: lifecycle, drafts: drafts, catalog: organization.Catalog, development: development, outbound: outbound);
        var plan = new PlanUsageTracker();

        var claudeOptions = new ClaudeCodeRuntimeOptions { ClaudePath = settings.Claude.Path };
        // ── nodi e Scheduler (Fase 2) ──
        var nodeManifests = new List<NodeManifest>();
        var nodesDir = Path.Combine(configRoot, "nodes");
        var nodeErrors = new List<string>();
        if (Directory.Exists(nodesDir))
        {
            foreach (var file in Directory.GetFiles(nodesDir, "*.node.yaml").Order(StringComparer.Ordinal))
            {
                var parsed = NodeManifestParser.Parse(File.ReadAllText(file));
                if (parsed.Manifest is { } m) nodeManifests.Add(m);
                else nodeErrors.AddRange(parsed.Errors.Select(e => $"{Path.GetFileName(file)}: {e}"));
            }
        }
        if (nodeErrors.Count > 0)
            throw new ControlPlaneStartupException(nodeErrors);
        var nodeRegistry = new NodeRegistry(nodeManifests);
        var taskStore = new SqliteTaskStore(Path.Combine(data, "state", "tasks.db"));
        var broker = new NodeCommandBroker();
        var wakeSender = overrides.WakeSender ?? new RelayWakeSender(new UdpWakeSender(), settings.LocalNode.Id, nodeRegistry, broker);
        var scheduler = new GECO.Omni.Workforce.Scheduling.TaskScheduler(taskStore, nodeRegistry, new LeaseTable(), wakeSender, audit, time, tenant => lifecycle.Tenants.Find(tenant) is { Kind: TenantKind.Internal });
        scheduler.NodeDown += broker.NodeDown; // un nodo caduto non lascia comandi né turni appesi
        var notifier = new SchedulerNotifier(bus, time);
        var nodeApi = new NodeApi(scheduler, nodeRegistry, new NodeKeyStore(Path.Combine(data, "nodes")), time, broker);

        // ── canale con il CEO ──
        var telegramHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(settings.Telegram.ApiBase is null ? 45 : 15) };
        var api = new TelegramBotApi(telegramHttp, settings.Telegram.BotToken!, settings.Telegram.ApiBase is { } b ? new Uri(b) : null);
        var channel = new TelegramUserChannel(api, settings.Telegram.CeoUserId);
        var formatter = new MessageFormatter(registry, gatewayOptions);
        IIntentClassifier? classifier = overrides.Classifier ?? (settings.Claude.UseClassifier
            ? new ClaudeIntentClassifier(claudeOptions, Path.Combine(data, "router"), settings.Claude.ClassifierModel)
            : null);
        var router = new MessageRouter(registry, rules, classifier, gatewayOptions);
        var commands = new CommandHandler(bus, registry, audit, budget, plan, pause, formatter, gatewayOptions, time, new NodeStatusView(nodeApi), budget, lifecycle);
        var gateway = new CeoGateway(bus, registry, approvals, channel, channelMap, audit, pause, router, commands, formatter, gatewayOptions, time, loggerFactory.CreateLogger<CeoGateway>());
        var pump = new OutboundPump(bus, channel, channelMap, formatter, gatewayOptions, time, loggerFactory.CreateLogger<OutboundPump>());
        var expiry = new ExpiryWorker(bus, approvals, registry, channel, channelMap, formatter, time, loggerFactory.CreateLogger<ExpiryWorker>());
        var voice = BuildVoice(settings);
        var poller = new TelegramPoller(api, gateway, channel, settings.Telegram.CeoUserId, voice,
            new TelegramPollerOptions { OffsetFile = Path.Combine(data, "state", "telegram.offset") }, loggerFactory.CreateLogger<TelegramPoller>());

        ITaskGate? taskGate = null;
        string[] localCapabilities = [];
        if (settings.UseScheduler)
        {
            if (nodeRegistry.Find(settings.LocalNode.Id) is not { } local || !local.Manifest.IsActive)
                throw new ControlPlaneStartupException([$"Workforce:LocalNode:Id '{settings.LocalNode.Id}' non è un nodo attivo in {nodesDir}."]);
            taskGate = new SchedulerTaskGate(scheduler, nodeRegistry, notifier, settings.LocalNode.Id, () => TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).TimeOfDay);
            var probe = new ProcessCapabilityProbe().WhenCommandSucceeds("claude-code", settings.Claude.Path, "--version");
            if (FindFfmpeg() is { } ffmpegPath)
                probe.WhenCommandSucceeds("ffmpeg", ffmpegPath, "-version");
            foreach (var (name, path) in settings.Repositories)
                probe.WhenPathExists("repo:" + name, path);
            var detected = probe.DetectAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult();
            // Un repository configurato e presente vale come la capacità generica «repo:progetti-personali» del manifest.
            var generic = detected.Any(c => c.StartsWith("repo:", StringComparison.Ordinal)) ? new[] { "repo:progetti-personali" } : [];
            localCapabilities = [.. detected, .. generic, .. settings.LocalNode.Capabilities];
        }

        // ── agenti ──
        var provisioner = new AgentProvisioner(new ProvisionerOptions
        {
            NodeRoot = data,
            TemplatesDirectory = Path.Combine(configRoot, "templates"),
            HookRelayPath = relay,
            HookEndpoint = new Uri(listen, "/hooks/pre-tool-use"),
            McpBusPath = busExe,
            BusEndpoint = new Uri(listen, "/bus/"),
            McpServers = settings.McpServers.ToDictionary(kv => kv.Key, kv => new McpServerSpec(kv.Value.Command, kv.Value.Args, kv.Value.Env), StringComparer.Ordinal),
        }, organization.Catalog);

        // ── self-improvement (Fase 6): la sandbox ha un suo Provisioner in una cartella a parte: le istruzioni vive degli agenti non si toccano mai ──
        var sandboxProvisioner = new AgentProvisioner(new ProvisionerOptions
        {
            NodeRoot = Path.Combine(data, "sandbox"),
            TemplatesDirectory = Path.Combine(configRoot, "templates"),
            HookRelayPath = relay,
            HookEndpoint = new Uri(listen, "/hooks/pre-tool-use"),
            McpBusPath = busExe,
            BusEndpoint = new Uri(listen, "/bus/"),
            McpServers = settings.McpServers.ToDictionary(kv => kv.Key, kv => new McpServerSpec(kv.Value.Command, kv.Value.Args, kv.Value.Env), StringComparer.Ordinal),
        }, organization.Catalog);
        ImprovementService? improvement = null;
        if (!settings.DisableImprovement)
        {
            improvement = new ImprovementService(lifecycle, registry, organization.Catalog, audit, audit,
                overrides.Sandbox ?? new ClaudeSandbox(claudeOptions, sandboxProvisioner, Path.Combine(data, "sandbox", "work")),
                overrides.Judge ?? new ClaudeJudge(claudeOptions, Path.Combine(data, "sandbox", "judge")),
                bus, new ImprovementStore(Path.Combine(data, "improvement")), settings.Improvement, time);
            commands.UseImprovement(improvement);
        }

        var runtime = new RemoteAwareRuntime(overrides.Runtime ?? new ClaudeCodeAgentRuntime(claudeOptions), broker, new Uri(publicUri, "/hooks/pre-tool-use"), new Uri(publicUri, "/bus/"));
        var runner = new AgentTaskRunner(bus, registry, provisioner, runtime, sessions, threads, outcomes, budget, audit, plan, time,
            new RunnerOptions { MaxConcurrentTurns = settings.MaxConcurrentTurns, PriorityTenant = "personale" }, loggerFactory.CreateLogger<AgentTaskRunner>(), pause,
            new RoutingWorkspaceProvider(overrides.Workspaces ?? new GitWorkspaceProvider(new LiveRepositories(settings.Repositories, lifecycle.Tenants)), broker), taskGate, improvement);

        var triggers = new CronTriggerService(registry, bus, zone, time);

        var parts = new ControlPlaneParts
        {
            Triggers = triggers,
            Lifecycle = lifecycle,
            Improvement = improvement,
            Development = development,
            Quarantine = quarantine,
            ExternalEvents = externalPipeline,
            Outbound = outbound,
            WhatsAppInbound = whatsAppInbound,
            Reports = reports,
            Nodes = nodeApi,
            Organization = organization, Audit = audit, Bus = bus, Policy = policy, Sessions = sessions, BusTools = busTools, Runner = runner,
            Gateway = gateway, Pump = pump, Expiry = expiry, Pause = pause, Approvals = approvals, Budget = budget, Poller = poller, Listen = listen, PublicUri = publicUri,
        };
        builder.Services.AddSingleton<ILoggerFactory>(loggerFactory); // il contenitore lo chiude allo spegnimento
        builder.Services.AddSingleton(parts);
        builder.Services.AddSingleton(new ClaudeCodePreToolUseHandler(sessions, policy));
        builder.Services.AddSingleton<IAgentSessionRegistry>(sessions);
        // Prima dei cicli: i servizi si fermano in ordine inverso, quindi gli store si chiudono quando i cicli sono già fermi.
        builder.Services.AddSingleton<IHostedService>(_ => new DisposeOnStop([audit, bus, approvals, budget, threads, channelMap, taskStore]));
        if (!overrides.DisableBackgroundLoops)
        {
            // AddSingleton<IHostedService>, non AddHostedService: questo registra UNA volta sola ogni tipo di implementazione, e i quattro cicli
            // sono lo stesso tipo (LoopService): ne partirebbe uno solo.
            builder.Services.AddSingleton<IHostedService>(_ => new LoopService("runner", ct => runner.RunAsync(ct)));
            builder.Services.AddSingleton<IHostedService>(_ => new LoopService("pump", ct => pump.RunAsync(TimeSpan.FromSeconds(1), ct)));
            builder.Services.AddSingleton<IHostedService>(_ => new LoopService("scadenze", ct => expiry.RunAsync(TimeSpan.FromSeconds(30), ct)));
            builder.Services.AddSingleton<IHostedService>(_ => new LoopService("telegram", ct => poller.RunAsync(ct)));
            builder.Services.AddSingleton<IHostedService>(_ => new LoopService("trigger", async ct =>
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30), time);
                do { await triggers.RunOnceAsync(ct).ConfigureAwait(false); }
                while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
            }));
            if (reports is not null)
                builder.Services.AddSingleton<IHostedService>(_ => new LoopService("report", async ct =>
                {
                    using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), time);
                    do { await reports.RunOnceAsync(ct).ConfigureAwait(false); }
                    while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
                }));
            if (improvement is not null)
                builder.Services.AddSingleton<IHostedService>(_ => new LoopService("miglioramento", async ct =>
                {
                    using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30), time);
                    do
                    {
                        await improvement.AdvanceAsync(ct).ConfigureAwait(false);
                        if (await improvement.RunCyclesAsync(ct).ConfigureAwait(false) is { } weekly)
                        {
                            var id = $"impreview_{time.GetUtcNow():yyyyMMdd}";
                            await bus.PublishAsync(new BusMessage(id, id, Ids.New("spn"), null, id, "personale", BusAddress.SystemComponent("improvement"), BusAddress.User, MessageType.Notify, NotificationPriority.Low,
                                TrustLevel.Internal, JsonSerializer.SerializeToElement(new { testo = weekly, categoria = "info" }), null, null, null, time.GetUtcNow()), ct).ConfigureAwait(false);
                        }
                    }
                    while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
                }));
            builder.Services.AddSingleton<IHostedService>(_ => new LoopService("scheduler", async ct =>
            {
                await scheduler.RecoverAsync(ct).ConfigureAwait(false);
                if (taskGate is not null)
                    nodeRegistry.Register(settings.LocalNode.Id, localCapabilities, time.GetUtcNow());
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), time);
                while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    if (taskGate is not null)
                        scheduler.Heartbeat(settings.LocalNode.Id, (await scheduler.ListActiveAsync(ct).ConfigureAwait(false)).Where(t => t.NodeId == settings.LocalNode.Id).Select(t => t.Id));
                    await notifier.NotifyAsync(await scheduler.TickAsync(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).TimeOfDay, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
                }
            }));
        }

        var app = builder.Build();
        MapEndpoints(app);
        NodeEndpoints.Map(app, nodeApi);
        if (whatsAppInbound is not null)
            MapWhatsApp(app, whatsAppInbound);

        if (!overrides.SkipClaudeCheck)
            CheckClaude(settings.Claude.Path);
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            _ = audit.AppendAsync(new WorkforceAuditEvent("personale", "system:controlplane", AuditEventTypes.ConfigChanged, "controlplane", "start",
                Data: JsonSerializer.SerializeToElement(new { agenti = registry.Manifests.Count, avvisi = organization.Warnings.Count, ascolto = listen.Authority })));
        });
        return app;
    }

    private static void MapEndpoints(WebApplication app)
    {
        app.MapPost("/hooks/pre-tool-use", async (HttpContext ctx, ClaudeCodePreToolUseHandler handler, ControlPlaneParts parts) =>
        {
            var source = Classify(ctx);
            if (source == Source.Other)
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            using var memory = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(memory, ctx.RequestAborted);
            var payload = memory.ToArray();
            // Da questa macchina vale l'identità della sessione (ADR-009). Dalla rete Tailscale no: la sessione è un identificativo, non un segreto, e chiunque nella tailnet potrebbe
            // chiamare l'hook a nome di un'altra. Serve il TOKEN del turno di quella stessa sessione, che il nodo mette nell'indirizzo dell'hook (ADR-015).
            if (source == Source.Tailnet && !HookTokenMatches(ctx, payload, parts))
                return Results.StatusCode(StatusCodes.Status401Unauthorized);
            var json = await handler.HandleAsync(payload, ctx.RequestAborted);
            return Results.Content(json, "application/json");
        });

        app.MapPost("/bus/tools/{tool}", async (string tool, HttpContext ctx, ControlPlaneParts parts) =>
        {
            if (Classify(ctx) == Source.Other)
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var auth = ctx.Request.Headers.Authorization.ToString();
            var token = auth.StartsWith("Bearer ", StringComparison.Ordinal) ? auth["Bearer ".Length..] : null;
            var session = parts.Sessions.ResolveByToken(token);
            if (session is null)
                return Results.StatusCode(StatusCodes.Status401Unauthorized);

            if (ctx.Request.ContentLength is > 64 * 1024)
                return Results.Json(new { ok = false, text = "Argomenti troppo grandi." }, statusCode: StatusCodes.Status413PayloadTooLarge);
            JsonElement args;
            try
            {
                using var memory = new MemoryStream();
                await ctx.Request.Body.CopyToAsync(memory, ctx.RequestAborted);
                if (memory.Length > 64 * 1024)
                    return Results.Json(new { ok = false, text = "Argomenti troppo grandi." }, statusCode: StatusCodes.Status413PayloadTooLarge);
                args = memory.Length == 0 ? default : JsonDocument.Parse(memory.ToArray()).RootElement.Clone();
            }
            catch (JsonException)
            {
                return Results.Json(new { ok = false, text = "Argomenti non validi: JSON malformato." }, statusCode: StatusCodes.Status400BadRequest);
            }

            var result = await parts.BusTools.ExecuteAsync(session, tool, args, ctx.RequestAborted);
            return Results.Json(new { ok = result.Ok, text = result.Text });
        });

        app.MapGet("/healthz", (HttpContext ctx) => Classify(ctx) == Source.Local ? Results.Json(new { status = "ok" }) : Results.StatusCode(StatusCodes.Status403Forbidden));
    }

    /// <summary>Endpoint del webhook WhatsApp: l'autenticazione è la firma HMAC del corpo (il traffico arriva da Meta, non dalla tailnet).</summary>
    private static void MapWhatsApp(WebApplication app, WhatsAppInboundHandler handler)
    {
        app.MapGet("/webhooks/whatsapp", (HttpContext ctx) =>
        {
            var challenge = handler.Verify(ctx.Request.Query["hub.mode"], ctx.Request.Query["hub.verify_token"], ctx.Request.Query["hub.challenge"]);
            return challenge is null ? Results.StatusCode(StatusCodes.Status403Forbidden) : Results.Text(challenge);
        });
        app.MapPost("/webhooks/whatsapp", async (HttpContext ctx) =>
        {
            if (ctx.Request.ContentLength is > 256 * 1024)
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            using var buffer = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(buffer, ctx.RequestAborted).ConfigureAwait(false);
            return Results.StatusCode(await handler.HandleAsync(buffer.ToArray(), ctx.Request.Headers["X-Hub-Signature-256"].ToString(), ctx.RequestAborted).ConfigureAwait(false));
        });
    }

    private enum Source { Local, Tailnet, Other }

    /// <summary>Da dove arriva la chiamata. I listener sono già solo loopback e (se attivo) l'indirizzo Tailscale: questo è il controllo in più.</summary>
    private static Source Classify(HttpContext ctx) =>
        ctx.Connection.RemoteIpAddress is not { } ip ? Source.Other
        : IPAddress.IsLoopback(ip) ? Source.Local
        : TailnetAddress.IsTailnet(ip) ? Source.Tailnet
        : Source.Other;

    private static bool HookTokenMatches(HttpContext ctx, byte[] payload, ControlPlaneParts parts)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (!doc.RootElement.TryGetProperty("session_id", out var id) || !Guid.TryParse(id.GetString(), out var sessionId))
                return false;
            var expected = parts.Sessions.Resolve(sessionId)?.BusToken;
            var presented = ctx.Request.Query["t"].ToString();
            if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(presented))
                return false;
            return CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(expected), System.Text.Encoding.UTF8.GetBytes(presented));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static IVoiceTranscriber? BuildVoice(WorkforceSettings settings)
    {
        // I vocali si attivano da soli se ffmpeg c'è: nel percorso indicato, nel PATH o nei collegamenti di WinGet. Senza ffmpeg i vocali restano spenti (il bot lo dice al CEO).
        var ffmpeg = !string.IsNullOrWhiteSpace(settings.Voice.FfmpegPath) ? settings.Voice.FfmpegPath : FindFfmpeg();
        if (ffmpeg is null)
            return null;
        var whisper = new WhisperAudioTranscriber(Options.Create(new WhisperOptions { ModelSize = settings.Voice.WhisperModel, Language = settings.Voice.Language }));
        return new WhisperVoiceTranscriber(whisper, ffmpeg, settings.Voice.Language);
    }

    internal static string? FindFfmpeg()
    {
        var name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim('"'), name);
            if (File.Exists(candidate))
                return candidate;
        }
        var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", name);
        return File.Exists(winget) ? winget : null;
    }

    private static string ResolveConfigRoot(WorkforceSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.ConfigRoot))
            return Path.GetFullPath(settings.ConfigRoot);
        // sviluppo: la cartella workforce/ del repository, risalendo dall'eseguibile
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Workforce.slnx")))
            dir = dir.Parent;
        return dir is not null ? Path.Combine(dir.FullName, "workforce") : Path.Combine(AppContext.BaseDirectory, "workforce");
    }

    private static string ToolPath(string appBase, string folder, string name)
    {
        var exe = Path.Combine(appBase, "tools", folder, name + (OperatingSystem.IsWindows() ? ".exe" : string.Empty));
        return File.Exists(exe) ? exe : Path.Combine(appBase, "tools", folder, name + ".dll");
    }

    private static void CheckClaude(string path)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(path, "--version") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true })
                ?? throw new InvalidOperationException();
            if (!p.WaitForExit(15_000))
            {
                p.Kill(entireProcessTree: true);
                throw new TimeoutException();
            }
            if (p.ExitCode != 0)
                throw new InvalidOperationException();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            throw new ControlPlaneStartupException([$"Claude Code non risponde a «{path} --version»: impostare Workforce:Claude:Path con il percorso per esteso (nel PATH di un servizio spesso non c'è)."]);
        }
    }
}

/// <summary>L'avvio non è possibile: l'elenco dice perché (mai un segreto).</summary>
public sealed class ControlPlaneStartupException : Exception
{
    /// <summary>Crea l'eccezione.</summary>
    public ControlPlaneStartupException(IReadOnlyList<string> errors) : base("Avvio non possibile:\n- " + string.Join("\n- ", errors)) => Errors = errors;

    /// <summary>I motivi.</summary>
    public IReadOnlyList<string> Errors { get; }
}

internal sealed class LoopService(string name, Func<CancellationToken, Task> loop) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await loop(stoppingToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { /* spegnimento */ }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Il ciclo «{name}» si è fermato: {ex.GetType().Name}");
            throw;
        }
    }
}

internal sealed class DisposeOnStop(IReadOnlyList<IDisposable> disposables) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var d in disposables)
            d.Dispose();
        return Task.CompletedTask;
    }
}
