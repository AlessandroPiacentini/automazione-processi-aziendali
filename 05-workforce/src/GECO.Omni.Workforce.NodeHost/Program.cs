using GECO.Omni.Workforce;
using GECO.Omni.Workforce.NodeAgent;
using GECO.Omni.Workforce.NodeHost;
using GECO.Omni.Workforce.Provisioning;
using GECO.Omni.Workforce.Runtime.ClaudeCode;
using GECO.Omni.Workforce.Scheduling;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

// Configurazione: appsettings.json, appsettings.Local.json (accanto all'eseguibile, mai nel repository), variabili Node__*.
// La chiave del nodo arriva da Node:KeyFile (un file fuori dal repository) o da Node__Key: mai da un file versionato, mai nei log.
var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddJsonFile("appsettings.Local.json", optional: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args)
    .Build();

var options = configuration.GetSection("Node").Get<NodeHostOptions>() ?? new NodeHostOptions();
var key = Environment.GetEnvironmentVariable("Node__Key");
if (string.IsNullOrWhiteSpace(key) && !string.IsNullOrWhiteSpace(options.KeyFile) && File.Exists(options.KeyFile))
    key = (await File.ReadAllTextAsync(options.KeyFile)).Trim();

var errors = options.Validate().ToList();
if (string.IsNullOrWhiteSpace(key))
    errors.Add("Manca la chiave del nodo: Node:KeyFile o la variabile d'ambiente Node__Key.");
if (errors.Count > 0)
{
    foreach (var e in errors)
        Console.Error.WriteLine("GECO.Workforce.NodeHost: " + e);
    return 2;
}

GECO.Omni.Workforce.Domain.AgentGitIdentity.Apply(options.AgentGitName, options.AgentGitEmail);

using var loggerFactory = LoggerFactory.Create(b => b
    .AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; })
    .AddFilter("System.Net.Http", LogLevel.Warning));
var log = loggerFactory.CreateLogger("NodeHost");

var tools = Path.Combine(AppContext.BaseDirectory, "tools");
var relay = options.HookRelayPath ?? Path.Combine(tools, "hookrelay", "GECO.Omni.Workforce.HookRelay.exe");
var bus = options.McpBusPath ?? Path.Combine(tools, "geco-bus", "GECO.Omni.Workforce.Mcp.Bus.dll");

var probe = new ProcessCapabilityProbe().WhenCommandSucceeds("claude-code", options.ClaudePath, "--version");
foreach (var (name, path) in options.Repositories)
    probe.WhenPathExists("repo:" + name, path);
var declared = new DeclaredCapabilities(probe, options);

var executor = new NodeCommandExecutor(options, relay, bus, new ClaudeCodeAgentRuntime(new ClaudeCodeRuntimeOptions { ClaudePath = options.ClaudePath }),
    new GitWorkspaceProvider(options.Repositories), new UdpWakeSender(), loggerFactory.CreateLogger<NodeCommandExecutor>());

using var http = new HttpClient { BaseAddress = new Uri(options.ControlPlane), Timeout = TimeSpan.FromSeconds(NodeProtocol.MaxPollWaitSeconds + 30) };
var agent = new GECO.Omni.Workforce.NodeAgent.NodeAgent(new NodeAgentClient(http, options.NodeId, key!), new NoTasks(), declared,
    new NodeAgentOptions { AcceptTasks = false }, loggerFactory.CreateLogger<GECO.Omni.Workforce.NodeAgent.NodeAgent>(), executor);

var stop = new CancellationTokenSource();
// Il token non si elimina mai prima dell'uscita: il gestore di chiusura del processo può scattare dopo la fine del programma.
void Stop()
{
    try { stop.Cancel(); }
    catch (ObjectDisposedException) { /* già finito */ }
}
Console.CancelKeyPress += (_, e) => { e.Cancel = true; Stop(); };
AppDomain.CurrentDomain.ProcessExit += (_, _) => Stop();

log.LogInformation("Nodo {Node} verso {Url}", options.NodeId, options.ControlPlane);
try
{
    await agent.RunAsync(stop.Token);
    return 0;
}
catch (NodeAuthenticationException ex)
{
    Console.Error.WriteLine("GECO.Workforce.NodeHost: " + ex.Message);
    return 3;
}
