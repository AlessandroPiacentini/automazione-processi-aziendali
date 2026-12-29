using GECO.Omni.Providers.Anthropic.Cli;

namespace GECO.Omni.Workforce.Runtime.ClaudeCode;

/// <summary>
/// Come si avvia un agente: i settings del CLI per un turno. Ogni scelta viene da una verifica con il CLI vero
/// (<c>docs/workforce/adr/ADR-009-enforcement-hook-e-configurazione-gestita.md</c>):
/// <list type="bullet">
/// <item><c>--setting-sources ""</c> + <c>--settings &lt;file gestito&gt;</c>: nessun settings dell'utente, del progetto o locale. Un
/// <c>disableAllHooks</c> scritto dall'agente nella sua cartella spegnerebbe anche gli hook passati con <c>--settings</c> (§8.3);</item>
/// <item><c>--strict-mcp-config</c>: solo i server MCP del file gestito, niente connettori claude.ai né MCP di plugin (§8.4);</item>
/// <item><c>--tools</c> con i soli tool del manifest e <c>--disable-slash-commands</c>: niente skill dell'utente e il costo fisso di
/// sessione da ~30k a ~6k token (§8.5);</item>
/// <item><c>--permission-mode dontAsk</c>: ciò che i permessi statici non consentono è negato, senza chiedere a nessuno;</item>
/// <item><b>le istruzioni dell'agente</b> (blocco di sicurezza, ruolo, mansione) arrivano con <c>--append-system-prompt-file</c> dal file gestito
/// <c>instructions.md</c>: con <c>--setting-sources ""</c> (o <c>user</c>) Claude Code <b>non carica nessun CLAUDE.md</b> (verificato col CLI 2.1.325), né quello
/// dell'agente né quello del repository. Il secondo è voluto: il contenuto di un repository è dato, non istruzione (doc 08 §2);</item>
/// <item>mai <c>--dangerously-skip-permissions</c>, mai <c>--bare</c> (incompatibile con il login del piano);</item>
/// <item><c>--session-id</c> scelto dal Runner (o <c>--resume</c>): la sessione è registrata per la policy prima che parta.</item>
/// </list>
/// </summary>
internal static class ClaudeCodeLaunch
{
    /// <summary>Il file gestito con le istruzioni dell'agente (nella cartella gestita, mai in quella di lavoro).</summary>
    public const string InstructionsFileName = "instructions.md";

    /// <summary>I settings del client CLI per <paramref name="request"/>.</summary>
    /// <exception cref="ArgumentException">Richiesta incoerente (sessione vuota, cartelle mancanti o sovrapposte).</exception>
    /// <exception cref="FileNotFoundException">Manca il file dei settings gestiti.</exception>
    public static ClaudeCliSettings Settings(AgentRunRequest request, ClaudeCodeRuntimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);
        if (request.SessionId == Guid.Empty)
            throw new ArgumentException("La sessione deve essere assegnata dal chiamante.", nameof(request));
        if (!Directory.Exists(request.WorkingDirectory))
            throw new ArgumentException($"Cartella di lavoro inesistente: {request.WorkingDirectory}", nameof(request));

        var managed = Path.GetFullPath(request.ManagedConfigDirectory);
        var work = Path.GetFullPath(request.WorkingDirectory);
        // Le due cartelle devono essere disgiunte: dentro la cartella di lavoro l'agente riscriverebbe la configurazione;
        // con la cartella di lavoro dentro quella gestita scriverebbe accanto al proprio settings.
        if (IsSameOrInside(managed, work) || IsSameOrInside(work, managed))
            throw new ArgumentException("La configurazione gestita e la cartella di lavoro dell'agente devono essere disgiunte: l'agente potrebbe riscrivere la configurazione.", nameof(request));

        var settingsPath = Path.Combine(managed, options.SettingsFileName);
        if (!File.Exists(settingsPath))
            throw new FileNotFoundException("Settings gestiti mancanti: senza, l'agente partirebbe senza hook.", settingsPath);
        var mcpPath = Path.Combine(managed, options.McpConfigFileName);
        var instructionsPath = Path.Combine(managed, InstructionsFileName);

        var extra = new List<string>
        {
            // Senza fonti di impostazioni i connettori dell'account non si caricano (verificato col CLI 2.1.325). Per chi li usa si ammette la sola
            // fonte «user» (il file dell'utente, che l'agente non scrive): project e local restano esclusi, quindi un disableAllHooks scritto
            // dall'agente nella sua cartella non ha effetto (ADR-009, ADR-011).
            "--setting-sources", request.UseAccountConnectors ? "user" : string.Empty,
            "--settings", settingsPath,
            "--disable-slash-commands",
            "--permission-mode", "dontAsk",
            "--no-chrome",
        };
        if (request.ResumeSession)
        {
            extra.Add("--resume");
            extra.Add(request.SessionId.ToString("D"));
        }
        else
        {
            extra.Add("--session-id");
            extra.Add(request.SessionId.ToString("D"));
        }

        return new ClaudeCliSettings
        {
            ClaudePath = options.ClaudePath,
            Model = request.Model,
            TimeoutSeconds = (int)Math.Ceiling(request.Timeout.TotalSeconds),
            BypassPermissions = false,
            // La sessione si persiste per poterla riprendere; la sceglie il Runner (sopra), non il client.
            PersistSession = true,
            // --strict-mcp-config esclude anche i connettori: per chi li usa non si può; i tool non previsti restano comunque negati da catalogo, hook e permessi statici.
            StrictMcpConfig = !request.UseAccountConnectors,
            McpConfigPath = File.Exists(mcpPath) ? mcpPath : null,
            AppendSystemPromptFile = File.Exists(instructionsPath) ? instructionsPath : null,
            Tools = [.. request.BuiltInTools],
            ExtraArguments = [.. extra],
        };
    }

    private static bool IsSameOrInside(string path, string folder)
    {
        var p = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var f = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return p.StartsWith(f, comparison);
    }
}
