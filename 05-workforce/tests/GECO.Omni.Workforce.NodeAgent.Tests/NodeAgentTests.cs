using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using GECO.Omni.Workforce.NodeAgent;
using Xunit;
using Agent = GECO.Omni.Workforce.NodeAgent.NodeAgent;

namespace GECO.Omni.Workforce.NodeAgent.Tests;

public sealed class NodeAgentTests
{
    private const string Key = "chiave-segreta-del-nodo-0123456789";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class FakeServer : HttpMessageHandler
    {
        public int Registers;
        public int Heartbeats;
        public List<string> Calls { get; } = [];
        public List<string> Finished { get; } = [];
        public Func<int, HttpStatusCode>? HeartbeatStatus { get; set; }
        public HttpStatusCode Register { get; set; } = HttpStatusCode.OK;
        public Queue<NodeTaskAssignment> Tasks { get; } = new();
        public string? LastNote;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            lock (Calls) Calls.Add(path);
            Assert.Equal("Bearer " + Key, request.Headers.Authorization?.ToString());
            if (path.EndsWith("/register", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref Registers);
                return Register == HttpStatusCode.OK ? Json(new NodeRegisterResponse(30)) : new HttpResponseMessage(Register);
            }
            if (path.EndsWith("/heartbeat", StringComparison.Ordinal))
            {
                var n = Interlocked.Increment(ref Heartbeats);
                var status = HeartbeatStatus?.Invoke(n) ?? HttpStatusCode.OK;
                return status == HttpStatusCode.OK ? Json(new NodeHeartbeatResponse(false, [])) : new HttpResponseMessage(status);
            }
            if (path.EndsWith("/poll", StringComparison.Ordinal))
            {
                NodeTaskAssignment? t;
                lock (Tasks) t = Tasks.Count > 0 ? Tasks.Dequeue() : null;
                if (t is null) await Task.Delay(50, ct);
                return Json(new NodePollResponse(t is null ? [] : [t]));
            }
            if (path.EndsWith("/finished", StringComparison.Ordinal))
            {
                var body = await request.Content!.ReadFromJsonAsync<NodeFinishedRequest>(Web, ct);
                lock (Finished) Finished.Add($"{body!.Success}");
                LastNote = body.Note;
            }
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value, options: Web) };
    }

    private sealed class Probe : ICapabilityProbe
    {
        public ValueTask<IReadOnlyList<string>> DetectAsync(CancellationToken ct) => ValueTask.FromResult<IReadOnlyList<string>>(["claude-code"]);
    }

    private sealed class Exec(Func<NodeTaskAssignment, CancellationToken, Task<TaskOutcome>> run) : ITaskExecutor
    {
        public Task<TaskOutcome> ExecuteAsync(NodeTaskAssignment task, ITaskReporter reporter, CancellationToken ct) => run(task, ct);
    }

    private static Agent Make(FakeServer server, ITaskExecutor exec) =>
        new(new NodeAgentClient(new HttpClient(server) { BaseAddress = new Uri("http://127.0.0.1:1/") }, "node.a", Key), exec, new Probe(),
            new NodeAgentOptions { PollWaitSeconds = 0, HeartbeatInterval = TimeSpan.FromMilliseconds(50), MinBackoff = TimeSpan.FromMilliseconds(20), ForbiddenRetry = TimeSpan.FromMilliseconds(50) });

    private static async Task Until(Func<bool> c)
    {
        var stop = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < stop) { if (c()) return; await Task.Delay(20); }
        Assert.Fail("Condizione non raggiunta in tempo.");
    }

    [Fact]
    public async Task Se_il_heartbeat_dice_409_il_nodo_ferma_i_task_e_si_ri_registra()
    {
        var server = new FakeServer { HeartbeatStatus = n => n == 3 ? HttpStatusCode.Conflict : HttpStatusCode.OK };
        server.Tasks.Enqueue(new NodeTaskAssignment("t1", "acme", "ops.dev", null));
        var cancelled = new TaskCompletionSource();
        var agent = Make(server, new Exec(async (_, ct) =>
        {
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { cancelled.TrySetResult(); throw; }
            return new TaskOutcome(true);
        }));
        using var cts = new CancellationTokenSource();
        var run = agent.RunAsync(cts.Token);

        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Until(() => server.Registers >= 2);
        Assert.Empty(server.Finished); // l'esito di un task tolto al nodo non si invia
        await cts.CancelAsync();
        await run;
    }

    [Fact]
    public async Task Una_chiave_rifiutata_ferma_l_agente_senza_mostrarla()
    {
        var server = new FakeServer { Register = HttpStatusCode.Unauthorized };
        var ex = await Assert.ThrowsAsync<NodeAuthenticationException>(() => Make(server, new Exec((_, _) => Task.FromResult(new TaskOutcome(true)))).RunAsync(CancellationToken.None));
        Assert.DoesNotContain(Key, ex.Message, StringComparison.Ordinal);
        Assert.Equal(1, server.Registers);
    }

    [Fact]
    public async Task Un_nodo_non_ammesso_riprova_a_registrarsi_senza_eseguire_nulla()
    {
        var server = new FakeServer { Register = HttpStatusCode.Forbidden };
        using var cts = new CancellationTokenSource();
        var run = Make(server, new Exec((_, _) => Task.FromResult(new TaskOutcome(true)))).RunAsync(cts.Token);
        await Until(() => server.Registers >= 3);
        await cts.CancelAsync();
        await run;
        Assert.DoesNotContain(server.Calls, c => c.EndsWith("/poll", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Un_esecutore_che_lancia_un_errore_chiude_il_task_come_fallito_senza_il_messaggio_dell_errore()
    {
        var server = new FakeServer();
        server.Tasks.Enqueue(new NodeTaskAssignment("t1", "acme", "ops.dev", null));
        var agent = Make(server, new Exec((_, _) => throw new InvalidOperationException("contiene dati riservati del cliente")));
        using var cts = new CancellationTokenSource();
        var run = agent.RunAsync(cts.Token);
        await Until(() => server.Finished.Count == 1);
        await cts.CancelAsync();
        await run;
        Assert.Equal(["False"], server.Finished);
        Assert.DoesNotContain("riservati", server.LastNote, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Non_esegue_piu_task_del_massimo_parallelo()
    {
        var server = new FakeServer();
        for (var i = 0; i < 3; i++) server.Tasks.Enqueue(new NodeTaskAssignment("t" + i, "acme", "ops.dev", null));
        var now = 0; var peak = 0;
        var agent = Make(server, new Exec(async (_, ct) =>
        {
            peak = Math.Max(peak, Interlocked.Increment(ref now));
            await Task.Delay(100, ct);
            Interlocked.Decrement(ref now);
            return new TaskOutcome(true);
        }));
        using var cts = new CancellationTokenSource();
        var run = agent.RunAsync(cts.Token);
        await Until(() => server.Finished.Count == 3);
        await cts.CancelAsync();
        await run;
        Assert.Equal(1, peak); // MaxParallelTasks di default = 1
    }

    [Fact]
    public async Task Le_capacita_non_configurate_non_vengono_mai_dichiarate()
    {
        var probe = new ProcessCapabilityProbe()
            .WhenPathExists("repo:inesistente", Path.Combine(Path.GetTempPath(), "non-esiste-" + Guid.NewGuid().ToString("N")))
            .WhenCommandSucceeds("ffmpeg", "comando-che-non-esiste-" + Guid.NewGuid().ToString("N"), "-version")
            .WhenPathExists("repo:qui", AppContext.BaseDirectory);
        Assert.Equal(["repo:qui"], await probe.DetectAsync(CancellationToken.None));
    }
}
