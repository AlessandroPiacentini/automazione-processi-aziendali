namespace GECO.Omni.Workforce.NodeHost;

/// <summary>
/// La configurazione del nodo (sezione <c>Node</c>). La chiave del nodo non sta nei file di configurazione del repository: arriva da <see cref="KeyFile"/> (un file fuori dal repository,
/// con i permessi dell'utente) o dalla variabile d'ambiente <c>Node__Key</c>, e non viene mai scritta nei log.
/// </summary>
public sealed class NodeHostOptions
{
    /// <summary>Indirizzo del control plane (loopback finché non c'è TLS, ADR-012).</summary>
    public string ControlPlane { get; set; } = "http://127.0.0.1:5199";

    /// <summary>Id del nodo nei manifest (<c>node.pc-fisso</c>).</summary>
    public string NodeId { get; set; } = string.Empty;

    /// <summary>File con la chiave del nodo (una riga).</summary>
    public string? KeyFile { get; set; }

    /// <summary>Cartella dei dati del nodo: <c>agents/</c> e <c>managed/</c>. Default <c>~/.geco-node</c>.</summary>
    public string? DataDirectory { get; set; }

    /// <summary>Percorso di <c>claude</c>.</summary>
    public string ClaudePath { get; set; } = "claude";

    /// <summary>Percorso di <c>HookRelay</c> (default: <c>tools/hookrelay</c> accanto all'host).</summary>
    public string? HookRelayPath { get; set; }

    /// <summary>Percorso di <c>geco-bus</c> (default: <c>tools/geco-bus</c> accanto all'host).</summary>
    public string? McpBusPath { get; set; }

    /// <summary>Repository presenti sul nodo (nome logico → percorso): il control plane li nomina, non sceglie mai un percorso.</summary>
    public Dictionary<string, string> Repositories { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Server MCP oltre a <c>geco-bus</c> presenti sul nodo (nome → comando).</summary>
    public Dictionary<string, NodeMcpServer> McpServers { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Capacità non verificabili con un comando (connettori dell'account, profilo di Chrome…): le dichiara chi configura il nodo. Valgono solo se sono anche nel manifest.</summary>
    public List<string> Capabilities { get; set; } = [];

    /// <summary>Nome con cui gli agenti firmano i commit su questo nodo (default: <c>GECO Workforce (agente)</c>).</summary>
    public string? AgentGitName { get; set; }

    /// <summary>Email con cui gli agenti firmano i commit su questo nodo.</summary>
    public string? AgentGitEmail { get; set; }

    /// <summary>Se vero questo nodo può inviare Wake-on-LAN per altri (è un relay sulla LAN).</summary>
    public bool WakeRelay { get; set; }

    /// <summary>Errori di configurazione (mai segreti).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!Uri.TryCreate(ControlPlane, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            errors.Add("Node:ControlPlane deve essere un URL http(s).");
        else if (uri.Scheme == "http" && !GECO.Omni.Workforce.Domain.TailnetAddress.IsSafeForPlainHttp(uri))
            errors.Add("Node:ControlPlane: http è ammesso solo verso loopback o la rete Tailscale (100.64.0.0/10, *.ts.net): altrimenti la chiave del nodo e i token di turno viaggerebbero in chiaro.");
        if (!NodeId.StartsWith("node.", StringComparison.Ordinal))
            errors.Add("Node:NodeId deve essere l'id di un nodo (node.<nome>).");
        return errors;
    }
}

/// <summary>Un server MCP del nodo.</summary>
public sealed class NodeMcpServer
{
    /// <summary>Eseguibile.</summary>
    public string Command { get; set; } = string.Empty;

    /// <summary>Argomenti.</summary>
    public List<string> Args { get; set; } = [];

    /// <summary>Variabili d'ambiente.</summary>
    public Dictionary<string, string> Env { get; set; } = new(StringComparer.Ordinal);
}
