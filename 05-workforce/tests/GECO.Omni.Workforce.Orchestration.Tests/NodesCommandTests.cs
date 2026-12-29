using Xunit;

namespace GECO.Omni.Workforce.Orchestration.Tests;

public sealed class NodesCommandTests : IDisposable
{
    private sealed class View : INodeStatusView
    {
        public List<string> Woken { get; } = [];

        public ValueTask<(IReadOnlyList<NodeStatusLine> Nodes, IReadOnlyList<TaskStatusLine> Tasks)> GetAsync(CancellationToken ct = default) =>
            ValueTask.FromResult<(IReadOnlyList<NodeStatusLine>, IReadOnlyList<TaskStatusLine>)>((
                [new NodeStatusLine("node.pc-fisso", "offline", 0, 3, true), new NodeStatusLine("node.vps", "sospeso", 0, 4, false)],
                [new TaskStatusLine("task_0123456789abcdef", "ops.dev", "queued", null, "nessun nodo online")]));

        public ValueTask<string> WakeAsync(string nodeId, CancellationToken ct = default)
        {
            Woken.Add(nodeId);
            return ValueTask.FromResult("Pacchetto di risveglio inviato a " + nodeId + ".");
        }
    }

    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public async Task Nodi_mostra_lo_stato_delle_macchine_e_la_coda()
    {
        var view = new View();
        _h.NodeView = view;
        _h.NewGateway();

        var text = (await _h.Commands.HandleAsync("/nodi")).Text;

        Assert.Contains("node.pc-fisso", text, StringComparison.Ordinal);
        Assert.Contains("si può svegliare", text, StringComparison.Ordinal);
        Assert.Contains("⛔ node.vps", text, StringComparison.Ordinal);
        Assert.Contains("ops.dev — queued", text, StringComparison.Ordinal);
        Assert.Empty(view.Woken); // leggere lo stato non sveglia nulla
    }

    [Fact]
    public async Task Nodi_sveglia_agisce_solo_sul_nodo_indicato()
    {
        var view = new View();
        _h.NodeView = view;
        _h.NewGateway();

        Assert.Contains("inviato", (await _h.Commands.HandleAsync("/nodi sveglia node.pc-fisso")).Text, StringComparison.Ordinal);
        Assert.Equal(["node.pc-fisso"], view.Woken);
        Assert.Contains("Quale nodo", (await _h.Commands.HandleAsync("/nodi sveglia")).Text, StringComparison.Ordinal);
        Assert.Single(view.Woken);
    }

    [Fact]
    public async Task Senza_gestione_dei_nodi_il_comando_lo_dice()
    {
        _h.NewGateway();
        Assert.Contains("non è attiva", (await _h.Commands.HandleAsync("/nodi")).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task L_help_elenca_il_comando()
    {
        _h.NewGateway();
        Assert.Contains("/nodi", (await _h.Commands.HandleAsync("/help")).Text, StringComparison.Ordinal);
    }
}
