using GECO.Omni.Workforce.NodeAgent;

namespace GECO.Omni.Workforce.NodeHost;

/// <summary>
/// Le capacità del nodo: quelle <b>verificate</b> (<c>claude --version</c>, repository che esistono) più quelle che chi configura il nodo dichiara. Un repository presente vale anche
/// come la capacità generica <c>repo:progetti-personali</c> dei manifest. Il control plane le incrocia con il manifest del nodo: ciò che non è nel manifest non conta.
/// </summary>
public sealed class DeclaredCapabilities(ICapabilityProbe verified, NodeHostOptions options) : ICapabilityProbe
{
    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<string>> DetectAsync(CancellationToken ct)
    {
        var detected = (await verified.DetectAsync(ct).ConfigureAwait(false)).ToList();
        if (detected.Any(c => c.StartsWith("repo:", StringComparison.Ordinal)))
            detected.Add("repo:progetti-personali");
        detected.AddRange(options.Capabilities);
        return [.. detected.Distinct(StringComparer.Ordinal)];
    }
}

/// <summary>Un nodo che esegue solo comandi non esegue «task» assegnati: il turno lo guida il control plane.</summary>
public sealed class NoTasks : ITaskExecutor
{
    /// <inheritdoc />
    public Task<TaskOutcome> ExecuteAsync(NodeTaskAssignment task, ITaskReporter reporter, CancellationToken ct) =>
        Task.FromResult(new TaskOutcome(false, "Questo nodo esegue solo comandi."));
}
