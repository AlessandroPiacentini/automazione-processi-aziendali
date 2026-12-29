using System.Text.Json;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>
/// <see cref="IPauseSwitch"/> persistito su file (scrittura atomica): una pausa non si perde se il processo cade o viene riavviato
/// (doc 08 §8). Se il file esiste ma è illeggibile, il sistema parte <b>in pausa</b> — fail-closed: meglio fermo che senza freno.
/// </summary>
public sealed class FilePauseSwitch : IPauseSwitch
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly HashSet<string> _agents = new(StringComparer.Ordinal);
    private bool _all;

    /// <summary>Apre l'interruttore sul file dato (creato alla prima scrittura).</summary>
    public FilePauseSwitch(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = Path.GetFullPath(path);
        if (!File.Exists(_path))
            return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(_path));
            _all = doc.RootElement.GetProperty("all").GetBoolean();
            foreach (var a in doc.RootElement.GetProperty("agents").EnumerateArray())
                _agents.Add(a.GetString() ?? throw new JsonException("agente nullo"));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IOException)
        {
            _all = true;
            _agents.Clear();
        }
    }

    /// <inheritdoc />
    public bool IsAllPaused { get { lock (_gate) return _all; } }

    /// <inheritdoc />
    public bool IsPaused(string tenant, string agentId)
    {
        lock (_gate)
            return _all || _agents.Contains(tenant + "/" + agentId);
    }

    /// <inheritdoc />
    public IReadOnlyList<string> PausedAgents { get { lock (_gate) return [.. _agents.Order(StringComparer.Ordinal)]; } }

    /// <inheritdoc />
    public void PauseAll(string by) { lock (_gate) { _all = true; Save(); } }

    /// <inheritdoc />
    public void Pause(string tenant, string agentId, string by) { lock (_gate) { _agents.Add(tenant + "/" + agentId); Save(); } }

    /// <inheritdoc />
    public void ResumeAll(string by) { lock (_gate) { _all = false; _agents.Clear(); Save(); } }

    /// <inheritdoc />
    public void Resume(string tenant, string agentId, string by) { lock (_gate) { _agents.Remove(tenant + "/" + agentId); Save(); } }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new { all = _all, agents = _agents.Order(StringComparer.Ordinal).ToArray() }));
        File.Move(temp, _path, overwrite: true);
    }
}
