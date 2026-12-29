using System.Text.Json;
using System.Text.Json.Nodes;

namespace GECO.Omni.Workforce.Runtime.ClaudeCode;

/// <summary>
/// I file della configurazione gestita di un agente (<see cref="AgentRunRequest.ManagedConfigDirectory"/>): <c>settings.json</c>
/// con permessi e hook, <c>mcp.json</c> con i server MCP. Li scrive il Provisioner fuori dalla cartella dell'agente.
/// </summary>
public static class ClaudeCodeManagedSettings
{
    /// <summary>
    /// Il <c>settings.json</c>: permessi statici (<paramref name="allow"/>, <paramref name="deny"/> nella sintassi di Claude Code,
    /// es. <c>Read</c>, <c>mcp__geco-bus__notify_user</c>) e un hook <c>PreToolUse</c> su <b>tutti</b> i tool che esegue
    /// <paramref name="hookCommand"/>. L'hook è di tipo <c>command</c>: il tipo <c>http</c> lascia passare la tool call quando
    /// l'endpoint non risponde (ADR-009), il relay invece esce con 2 e la blocca.
    /// </summary>
    public static string Settings(string hookCommand, IEnumerable<string> allow, IEnumerable<string>? deny = null, int hookTimeoutSeconds = 15)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(hookCommand);
        var settings = new JsonObject
        {
            ["permissions"] = new JsonObject
            {
                ["allow"] = ToArray(allow),
                ["deny"] = ToArray(deny ?? []),
                ["defaultMode"] = "dontAsk",
            },
            ["hooks"] = new JsonObject
            {
                ["PreToolUse"] = new JsonArray(
                    new JsonObject
                    {
                        ["matcher"] = "*",
                        ["hooks"] = new JsonArray(
                            new JsonObject
                            {
                                ["type"] = "command",
                                ["command"] = hookCommand,
                                ["timeout"] = hookTimeoutSeconds,
                            }),
                    }),
            },
            ["disableAllHooks"] = false,
        };
        return settings.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Scadenza del comando dell'hook (secondi): inferiore al timeout dell'hook e superiore a quella interna del relay.</summary>
    public const int CommandTimeoutSeconds = 9;

    /// <summary>
    /// Il comando dell'hook: il relay che inoltra il payload a <paramref name="endpoint"/>, seguito da <c>|| exit 2</c>. Claude Code
    /// blocca la tool call solo con exit 2: se il relay non parte (file mancante: bash esce con 127, verificato) la tool call
    /// passerebbe. Con la guardia ogni fallimento del comando è un blocco. Le barre sono in avanti e i valori tra virgolette: su
    /// Windows Claude Code esegue gli hook con Git Bash.
    /// </summary>
    public static string HookCommand(string relayExecutable, Uri endpoint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relayExecutable);
        ArgumentNullException.ThrowIfNull(endpoint);
        var exe = relayExecutable.Replace('\\', '/');
        if (exe.Contains('"', StringComparison.Ordinal) || exe.Contains('$', StringComparison.Ordinal) || exe.Contains('`', StringComparison.Ordinal))
            throw new ArgumentException("Percorso del relay con caratteri che la shell interpreta.", nameof(relayExecutable));
        var url = endpoint.AbsoluteUri; // un URI assoluto è già codificato: niente spazi né virgolette
        var invoke = exe.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? $"dotnet \"{exe}\" \"{url}\""
            : $"\"{exe}\" \"{url}\"";
        // Se l'hook supera il suo timeout Claude Code LASCIA PASSARE la tool call (verificato col CLI 2.1.325: un hook che dorme più del
        // timeout non blocca nulla). Per questo il comando si ferma da solo PRIMA (`timeout`, coreutils della Git Bash): la scadenza diventa
        // exit 124 e `|| exit 2` la trasforma in un blocco. Scadenze a scalare: relay 6 s < comando 9 s < hook 15 s.
        return $"timeout {CommandTimeoutSeconds} {invoke} || exit 2";
    }

    /// <summary>
    /// Il <c>mcp.json</c> con un server stdio per voce (nome → comando e argomenti).
    /// </summary>
    public static string McpConfig(IReadOnlyDictionary<string, (string Command, IReadOnlyList<string> Args)> servers)
    {
        ArgumentNullException.ThrowIfNull(servers);
        var map = new JsonObject();
        foreach (var (name, (command, args)) in servers)
        {
            map[name] = new JsonObject
            {
                ["type"] = "stdio",
                ["command"] = command,
                ["args"] = ToArray(args),
            };
        }

        return new JsonObject { ["mcpServers"] = map }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// Come <see cref="McpConfig(IReadOnlyDictionary{string, ValueTuple{string, IReadOnlyList{string}}})"/> ma con le variabili d'ambiente
    /// del server (es. il token di turno di <c>geco-bus</c>, ADR-010): stanno nel file gestito, che l'agente non scrive.
    /// </summary>
    public static string McpConfig(IReadOnlyDictionary<string, McpServerSpec> servers)
    {
        ArgumentNullException.ThrowIfNull(servers);
        var map = new JsonObject();
        foreach (var (name, spec) in servers)
        {
            var entry = new JsonObject
            {
                ["type"] = "stdio",
                ["command"] = spec.Command,
                ["args"] = ToArray(spec.Args),
            };
            if (spec.Env.Count > 0)
            {
                var env = new JsonObject();
                foreach (var (key, value) in spec.Env)
                    env[key] = value;
                entry["env"] = env;
            }
            map[name] = entry;
        }

        return new JsonObject { ["mcpServers"] = map }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static JsonArray ToArray(IEnumerable<string> items) => new([.. items.Select(i => (JsonNode?)JsonValue.Create(i))]);
}

/// <summary>Un server MCP stdio da avviare per l'agente.</summary>
/// <param name="Command">Eseguibile.</param>
/// <param name="Args">Argomenti.</param>
/// <param name="Env">Variabili d'ambiente.</param>
public sealed record McpServerSpec(string Command, IReadOnlyList<string> Args, IReadOnlyDictionary<string, string> Env)
{
    /// <summary>Server senza variabili d'ambiente.</summary>
    public McpServerSpec(string command, IReadOnlyList<string> args) : this(command, args, new Dictionary<string, string>()) { }
}
