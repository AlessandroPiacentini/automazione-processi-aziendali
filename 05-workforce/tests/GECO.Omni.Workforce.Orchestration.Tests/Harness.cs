using System.Text.Json;
using System.Text.Json.Nodes;
using GECO.Omni.Workforce.Audit;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Orchestration;
using GECO.Omni.Workforce.Orchestration.Gateway;
using GECO.Omni.Workforce.Policy;
using GECO.Omni.Workforce.Provisioning;
using System.Runtime.CompilerServices;
using GECO.Omni.Workforce.Registry;
using GECO.Omni.Workforce.Storage.Sqlite;
using Microsoft.Data.Sqlite;

namespace GECO.Omni.Workforce.Orchestration.Tests;

internal sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>
/// Il nucleo vero, su file temporanei: organizzazione reale del repository (con tutti gli agenti in servizio), audit per tenant,
/// bus con outbox, approvazioni e budget su SQLite, PolicyEngine e MessagePolicy.
/// </summary>
internal sealed class Harness : IDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);
    public static readonly AgentIdentity Cal = new("ops.calendario", "personale");
    public static readonly AgentIdentity Developer = new("ops.dev", "personale");
    public static readonly AgentIdentity Mgr = new("mgr.operations", "personale");
    public static readonly AgentIdentity Dir = new("dir.generale", "personale");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-orch-" + Guid.NewGuid().ToString("N"));

    public TestClock Clock { get; } = new(T0);
    public LoadedOrganization Org { get; }
    public ManifestRegistry Registry { get; }
    public InMemoryAgentSessionRegistry Sessions { get; } = new();
    public SqliteWorkforceAudit Audit { get; }
    public SqliteAgentBus Bus { get; }
    public SqliteApprovalStore Approvals { get; }
    public SqliteBudgetLedger Budget { get; }
    public PolicyEngine Policy { get; }
    public TaskOutcomeTracker Outcomes { get; } = new();
    public BusToolService Tools { get; }
    public AgentLifecycle Lifecycle { get; }
    public HiringDrafts Drafts { get; }
    public SqliteWorkItemStore WorkItems { get; }
    public DevelopmentService Development { get; }
    public FakeCrm Crm { get; } = new();
    public RecordingWhatsApp Whatsapp { get; } = new();
    public RecordingSocial Social { get; } = new();
    public ScriptedQuarantineModel QuarantineModel { get; } = new();
    public SqliteReferenceStore References { get; }
    public QuarantineService Quarantine { get; }
    public ExternalEventPipeline Pipeline { get; }
    public OutboundService Outbound { get; }
    public OutboundOptions OutboundSettings { get; } = new() { AllowedDomains = ["geco.example"] };
    public SqliteThreadSessions Threads { get; }
    public PlanUsageTracker Plan { get; } = new();
    public AgentProvisioner Provisioner { get; }
    public SqliteChannelMessageMap ChannelMap { get; }
    public FilePauseSwitch Pause { get; }

    public Harness()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "GECO.Omni.Workforce.slnx")))
            root = root.Parent;
        RepoRoot = root?.FullName ?? throw new InvalidOperationException("Radice del repository non trovata.");

        Org = OrganizationLoader.Load(Path.Combine(RepoRoot, "workforce", "agents"));
        Registry = new ManifestRegistry(Org.Registry.Manifests.Select(Active));

        Audit = new SqliteWorkforceAudit(Path.Combine(_dir, "audit"), Clock);
        Budget = new SqliteBudgetLedger(Path.Combine(_dir, "budget.db"));
        Approvals = new SqliteApprovalStore(Path.Combine(_dir, "approvals.db"));
        Bus = new SqliteAgentBus(Path.Combine(_dir, "bus.db"), new MessagePolicy(Registry, new TenantWorkGate(new TenantStore(Path.Combine(_dir, "org", "tenants")))), Audit, Clock);
        Pause = new FilePauseSwitch(Path.Combine(_dir, "pause.json"));
        ChannelMap = new SqliteChannelMessageMap(Path.Combine(_dir, "channel.db"));
        Policy = new PolicyEngine(Registry, Org.Catalog, Approvals, Budget, Audit, Sessions, Clock, pause: Pause);
        Lifecycle = new AgentLifecycle(Registry, Org.Catalog, Path.Combine(_dir, "org"), Audit, Clock);
        Drafts = new HiringDrafts(Path.Combine(_dir, "org", "drafts"), Clock);
        WorkItems = new SqliteWorkItemStore(Path.Combine(_dir, "workitems.db"));
        Development = new DevelopmentService(Lifecycle.Tenants, WorkItems, new GitCli(), new ProcessVerificationRunner(), Registry, Approvals, Audit, Clock, TimeSpan.FromMinutes(2));
        References = new SqliteReferenceStore(Path.Combine(_dir, "references.db"));
        Quarantine = new QuarantineService(QuarantineModel, Audit);
        Pipeline = new ExternalEventPipeline(Quarantine, Bus, References, Registry, Clock);
        Outbound = new OutboundService(Crm, Whatsapp, Social, References, Approvals, Registry, Bus, Audit, OutboundSettings, Clock, Audit);
        Tools = new BusToolService(Policy, Policy, Bus, Registry, Approvals, Outcomes, Clock, lifecycle: Lifecycle, drafts: Drafts, catalog: Org.Catalog, development: Development, outbound: Outbound);
        Threads = new SqliteThreadSessions(Path.Combine(_dir, "threads.db"));

        var bin = Path.Combine(_dir, "bin");
        System.IO.Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(bin, "relay.exe"), "x");
        File.WriteAllText(Path.Combine(bin, "bus.exe"), "x");
        Provisioner = new AgentProvisioner(new ProvisionerOptions
        {
            NodeRoot = Path.Combine(_dir, "node"),
            TemplatesDirectory = Path.Combine(RepoRoot, "workforce", "templates"),
            HookRelayPath = Path.Combine(bin, "relay.exe"),
            HookEndpoint = new Uri("http://127.0.0.1:5199/hooks/pre-tool-use"),
            McpBusPath = Path.Combine(bin, "bus.exe"),
            BusEndpoint = new Uri("http://127.0.0.1:5199/bus/"),
            McpServers = new Dictionary<string, GECO.Omni.Workforce.Runtime.ClaudeCode.McpServerSpec> { ["geco-calendar"] = new("C:/geco/calendar.exe", []) },
        }, Org.Catalog);
    }

    public const string CeoId = "42";

    public static readonly RoutingRule[] DefaultRules = [new RoutingRule("ops.calendario", ["calendario", "appuntamento", "riunione", "call", "agenda", "sposta", "meeting"])];

    public INodeStatusView? NodeView { get; set; }

    public CommandHandler Commands { get; private set; } = null!;

    public GatewayParts NewGateway(IIntentClassifier? classifier = null, GatewayOptions? options = null, IReadOnlyList<RoutingRule>? rules = null)
    {
        var opts = options ?? new GatewayOptions { CeoChannelUserId = CeoId };
        var channel = new FakeChannel();
        var formatter = new MessageFormatter(Registry, opts);
        var router = new MessageRouter(Registry, rules ?? DefaultRules, classifier, opts);
        Commands = new CommandHandler(Bus, Registry, Audit, Budget, Plan, Pause, formatter, opts, Clock, NodeView, Budget, Lifecycle);
        var commands = Commands;
        var gateway = new CeoGateway(Bus, Registry, Approvals, channel, ChannelMap, Audit, Pause, router, commands, formatter, opts, Clock);
        var pump = new OutboundPump(Bus, channel, ChannelMap, formatter, opts, Clock);
        var expiry = new ExpiryWorker(Bus, Approvals, Registry, channel, ChannelMap, formatter, Clock);
        return new GatewayParts(gateway, pump, expiry, channel, router);
    }

    public IWorkspaceProvider? Workspaces { get; set; }

    public AgentTaskRunner NewRunner(IAgentRuntime runtime, RunnerOptions? options = null, IShadowObserver? shadow = null) =>
        new(Bus, Registry, Provisioner, runtime, Sessions, Threads, Outcomes, Budget, Audit, Plan, Clock, options ?? new RunnerOptions { MaxConcurrentTurns = 2 }, pause: Pause, workspaces: Workspaces, shadow: shadow);

    public string RepoRoot { get; }

    public string Directory => _dir;

    /// <summary>Lo stesso manifest con lo stato «attivo»: nei test tutti gli agenti sono in servizio.</summary>
    private static AgentManifest Active(AgentManifest m)
    {
        var node = JsonSerializer.SerializeToNode(m)!.AsObject();
        node["stato"] = "attivo";
        return node.Deserialize<AgentManifest>()!;
    }

    /// <summary>Apre un turno per l'agente: sessione registrata con un token di turno.</summary>
    public AgentSession StartSession(AgentIdentity agent, TrustLevel trust = TrustLevel.Internal, string? taskMessageId = null, string? trace = null)
    {
        var session = new AgentSession(Guid.NewGuid(), agent, trace ?? Ids.New("trc"), Ids.New("spn"), Ids.New("thr"), trust, InMemoryAgentSessionRegistry.NewBusToken(), taskMessageId);
        Sessions.Register(session);
        return session;
    }

    /// <summary>Accoda un task del CEO per l'agente e restituisce il suo id.</summary>
    public async Task<string> QueueTaskAsync(AgentIdentity agent, string text = "fai qualcosa", string from = "user")
    {
        var id = Ids.New("msg");
        var message = new BusMessage(id, Ids.New("trc"), Ids.New("spn"), null, Ids.New("thr"), agent.TenantId, BusAddress.TryParse(from)!.Value, BusAddress.Agent(agent.AgentId),
            MessageType.Task, NotificationPriority.Normal, TrustLevel.Internal, JsonSerializer.SerializeToElement(new { testo = text }), null, null, null, Clock.GetUtcNow());
        var result = await Bus.PublishAsync(message);
        if (!result.Accepted)
            throw new InvalidOperationException(result.Reason);
        return id;
    }

    public static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    public void Dispose()
    {
        References.Dispose();
        WorkItems.Dispose();
        Audit.Dispose();
        Bus.Dispose();
        Approvals.Dispose();
        Budget.Dispose();
        Threads.Dispose();
        ChannelMap.Dispose();
        SqliteConnection.ClearAllPools();
        try { System.IO.Directory.Delete(_dir, recursive: true); } catch (IOException) { /* best effort */ }
    }
}

/// <summary>
/// Un runtime scriptato: al posto di <c>claude</c> esegue uno script che, dentro il turno, parla con il bus attraverso
/// <see cref="BusToolService"/> come farebbe <c>geco-bus</c> (stessa sessione registrata dal Runner).
/// </summary>
internal sealed class ScriptedRuntime(Harness harness) : IAgentRuntime
{
    public List<AgentRunRequest> Requests { get; } = [];
    public Func<AgentRunRequest, AgentSession, Task<AgentRunResult>> Script { get; set; } = (_, _) => Task.FromResult(new AgentRunResult { IsError = false });
    public Exception? ThrowBeforeRun { get; set; }
    public IReadOnlyList<PlanUsageWindow>? PlanWindows { get; set; }
    public int Running;
    public int MaxRunning;
    public List<AgentSession?> SessionsSeenDuring { get; } = [];

    public async IAsyncEnumerable<AgentRunEvent> RunAsync(AgentRunRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        lock (Requests) Requests.Add(request);
        if (ThrowBeforeRun is { } ex)
            throw ex;

        var now = Interlocked.Increment(ref Running);
        int seen;
        do { seen = MaxRunning; } while (now > seen && Interlocked.CompareExchange(ref MaxRunning, now, seen) != seen);

        var session = harness.Sessions.Resolve(request.SessionId);
        lock (SessionsSeenDuring) SessionsSeenDuring.Add(session);
        yield return new AgentSessionStarted(request.SessionId.ToString(), request.Model, [], []);

        AgentRunResult result;
        try
        {
            result = await Script(request, session!);
        }
        finally
        {
            Interlocked.Decrement(ref Running);
        }

        if (PlanWindows is not null)
            yield return new PlanUsageObserved(PlanWindows);
        yield return new AgentRunCompleted(result);
    }

    /// <summary>Chiama un tool geco-bus come l'agente.</summary>
    public ValueTask<BusToolResult> Call(AgentSession session, string tool, string args = "{}") =>
        harness.Tools.ExecuteAsync(session, tool, Harness.J(args));
}

internal sealed record GatewayParts(CeoGateway Gateway, OutboundPump Pump, ExpiryWorker Expiry, FakeChannel Channel, MessageRouter Router);

/// <summary>Un canale finto: registra ciò che il sistema manda al CEO.</summary>
internal sealed class FakeChannel : IUserChannel
{
    private int _next;
    public List<(string Id, OutboundMessage Message)> Sent { get; } = [];
    public List<(string Id, string Text)> Closed { get; } = [];
    public List<(string CallbackId, string Text)> Acks { get; } = [];
    public bool FailSends { get; set; }

    public ValueTask<string> SendAsync(OutboundMessage message, CancellationToken ct = default)
    {
        if (FailSends) throw new IOException("Telegram non risponde");
        var id = "c" + Interlocked.Increment(ref _next);
        lock (Sent) Sent.Add((id, message));
        return ValueTask.FromResult(id);
    }

    public ValueTask CloseAsync(string channelMessageId, string newText, CancellationToken ct = default)
    {
        lock (Closed) Closed.Add((channelMessageId, newText));
        return ValueTask.CompletedTask;
    }

    public ValueTask AcknowledgeAsync(string callbackId, string text, CancellationToken ct = default)
    {
        lock (Acks) Acks.Add((callbackId, text));
        return ValueTask.CompletedTask;
    }

    public OutboundMessage Last => Sent[^1].Message;
    public string LastId => Sent[^1].Id;
}

/// <summary>Un runtime che produce eventi e poi aspetta (come un modello che sta lavorando): si ferma solo se lo si annulla, come il client del CLI che chiude il processo.</summary>
internal sealed class StreamingRuntime : IAgentRuntime
{
    public List<AgentRunRequest> Requests { get; } = [];
    public Func<AgentRunRequest, IEnumerable<AgentRunEvent>> Events { get; set; } = _ => [];
    public bool WasCancelled;
    public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async IAsyncEnumerable<AgentRunEvent> RunAsync(AgentRunRequest request, [EnumeratorCancellation] CancellationToken ct = default)
    {
        lock (Requests) Requests.Add(request);
        yield return new AgentSessionStarted(request.SessionId.ToString(), request.Model, [], []);
        foreach (var e in Events(request))
            yield return e;
        Started.TrySetResult();
        try
        {
            await Task.Delay(Timeout.Infinite, ct); // il modello «sta lavorando»
        }
        catch (OperationCanceledException)
        {
            WasCancelled = true;
            throw;
        }
        yield return new AgentRunCompleted(new AgentRunResult { IsError = false });
    }
}

internal sealed class FakeClassifier(Func<string, IntentClassification?> classify) : IIntentClassifier
{
    public int Calls;
    public ValueTask<IntentClassification?> ClassifyAsync(string text, IReadOnlyList<RoutingTarget> targets, CancellationToken ct = default)
    {
        Interlocked.Increment(ref Calls);
        return ValueTask.FromResult(classify(text));
    }
}

internal sealed class FakeCrm : ICrmClient
{
    public Dictionary<string, Lead> Leads { get; } = new(StringComparer.Ordinal);
    public List<(string Id, string Stage, string? Note)> Updates { get; } = [];

    public ValueTask<IReadOnlyList<Lead>> NewLeadsAsync(string tenant, DateTimeOffset since, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<Lead>>([.. Leads.Values.Where(l => l.CreatedAt > since)]);

    public ValueTask<Lead?> GetLeadAsync(string tenant, string leadId, CancellationToken ct = default) => ValueTask.FromResult(tenant == "personale" ? Leads.GetValueOrDefault(leadId) : null);

    public ValueTask<Lead?> FindByPhoneAsync(string tenant, string phone, CancellationToken ct = default) => ValueTask.FromResult(Leads.Values.FirstOrDefault(l => l.Phone == phone));

    public ValueTask UpdateLeadAsync(string tenant, string leadId, string stage, string? note, CancellationToken ct = default)
    {
        Updates.Add((leadId, stage, note));
        if (Leads.TryGetValue(leadId, out var l))
            Leads[leadId] = l with { Stage = stage };
        return ValueTask.CompletedTask;
    }
}

internal sealed class RecordingWhatsApp : IWhatsAppSender
{
    public List<(string Phone, string Text)> Sent { get; } = [];

    public bool Fail { get; set; }

    public ValueTask SendTextAsync(string phone, string text, CancellationToken ct = default)
    {
        if (Fail)
            throw new InvalidOperationException("rete assente");
        Sent.Add((phone, text));
        return ValueTask.CompletedTask;
    }
}

internal sealed class RecordingSocial : ISocialPublisher
{
    public List<string> Actions { get; } = [];

    public ValueTask ReplyAsync(string platform, string targetId, string text, CancellationToken ct = default)
    {
        Actions.Add($"reply|{platform}|{targetId}|{text}");
        return ValueTask.CompletedTask;
    }

    public ValueTask PostAsync(string platform, string text, CancellationToken ct = default)
    {
        Actions.Add($"post|{platform}|{text}");
        return ValueTask.CompletedTask;
    }
}

/// <summary>Un «modello» di quarantena pilotato dal test: restituisce ciò che il test decide (anche output ostili).</summary>
internal sealed class ScriptedQuarantineModel : IQuarantineModel
{
    public Func<string, string, string?> Script { get; set; } = (_, _) => """{"intent":"interesse","sentiment":"positivo","lingua":"it","segnali_rischio":[],"citazione_breve":"Buongiorno, mi interessa"}""";

    public int Calls { get; private set; }

    public ValueTask<string?> ExtractAsync(string instruction, string content, CancellationToken ct = default)
    {
        Calls++;
        return ValueTask.FromResult(Script(instruction, content));
    }
}
