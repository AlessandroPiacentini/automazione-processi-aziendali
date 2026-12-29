using System.Text.Json;
using System.Text.RegularExpressions;

namespace GECO.Omni.Workforce.Domain;

/// <summary>Rischio di una capability (doc 05 §1.1).</summary>
public enum CapabilityRisk
{
    /// <summary>Lettura o effetto reversibile e interno.</summary>
    Low,
    /// <summary>Effetto interno non banale.</summary>
    Medium,
    /// <summary>Effetto verso terzi o difficile da annullare.</summary>
    High,
    /// <summary>Pagamenti, push su main, comunicazioni ai clienti: mai senza approvazione.</summary>
    Critical,
}

/// <summary>Una capability del catalogo.</summary>
/// <param name="Name">Nome (<c>dominio.azione[_qualificatore]</c>).</param>
/// <param name="Risk">Rischio.</param>
/// <param name="Baseline">Vero se ogni agente la possiede di base (es. notificare il CEO), salvo divieto esplicito.</param>
/// <param name="ExternalSource">Vero se ciò che il tool restituisce può contenere testo scritto da terzi (descrizioni di inviti, email, pagine): dopo il primo uso la sessione è «contaminata» e le azioni rischiose chiedono approvazione.</param>
public sealed record CapabilityDefinition(string Name, CapabilityRisk Risk, bool Baseline = false, bool ExternalSource = false);

/// <summary>Una condizione sugli argomenti di una tool call, per scegliere la capability.</summary>
/// <param name="Path">Proprietà (con punti per annidare): <c>attendees</c>, <c>event.guests</c>.</param>
/// <param name="Kind">Che cosa verificare.</param>
/// <param name="Value">Valore per <see cref="ConditionKind.Equals"/>.</param>
public sealed record ArgumentCondition(string Path, ConditionKind Kind, string? Value = null)
{
    /// <summary>Tempo massimo per una verifica con espressione regolare: oltre, la condizione non è soddisfatta (fail-closed, niente ReDoS).</summary>
    public static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    /// <summary>Vero se gli argomenti soddisfano la condizione (senza una cartella di lavoro: <see cref="ConditionKind.InWorkspace"/> non è mai soddisfatta).</summary>
    public bool Matches(JsonElement input) => Matches(input, null);

    /// <summary>Vero se gli argomenti soddisfano la condizione; <paramref name="workspaceRoot"/> è la cartella di lavoro dell'agente (per <see cref="ConditionKind.InWorkspace"/>).</summary>
    public bool Matches(JsonElement input, string? workspaceRoot, IReadOnlyDictionary<string, string>? resolvedPaths = null)
    {
        var found = TryGet(input, Path, out var element);
        return Kind switch
        {
            ConditionKind.Regex => found && element.ValueKind == JsonValueKind.String && RegexTest(element.GetString()!, Value!, expected: true),
            ConditionKind.NotRegex => !found || (element.ValueKind == JsonValueKind.String && RegexTest(element.GetString()!, Value!, expected: false)),
            // Il controllo sul percorso scritto dall'agente c'è SEMPRE. Se chi vede il vero file system (il relay sul nodo) ha risolto i link e allega dove punta davvero,
            // anche quel percorso deve stare dentro: i percorsi reali possono solo restringere, mai allargare (un valore falsificato non apre nulla).
            ConditionKind.InWorkspace => workspaceRoot is not null && (!found || IsEmpty(element) || (element.ValueKind == JsonValueKind.String && WorkspacePaths.IsWithin(workspaceRoot, element.GetString()!)
                && (resolvedPaths is null || !resolvedPaths.TryGetValue(Path, out var real) || WorkspacePaths.IsWithin(workspaceRoot, real)))),
            ConditionKind.NonEmpty => found && !IsEmpty(element),
            ConditionKind.Empty => !found || IsEmpty(element),
            ConditionKind.Equals => found && element.ValueKind == JsonValueKind.String && string.Equals(element.GetString(), Value, StringComparison.Ordinal),
            _ => false,
        };
    }

    // Una verifica che non si conclude in tempo non è soddisfatta, in entrambi i versi.
    private static bool RegexTest(string text, string pattern, bool expected)
    {
        try
        {
            return Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, RegexTimeout) == expected;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static bool TryGet(JsonElement input, string path, out JsonElement element)
    {
        element = input;
        foreach (var segment in path.Split('.'))
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(segment, out var next))
                return false;
            element = next;
        }
        return true;
    }

    private static bool IsEmpty(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => true,
        JsonValueKind.String => string.IsNullOrWhiteSpace(e.GetString()),
        JsonValueKind.Array => e.GetArrayLength() == 0,
        JsonValueKind.Object => !e.EnumerateObject().Any(),
        JsonValueKind.False => true,
        _ => false,
    };
}

/// <summary>Che cosa verifica una <see cref="ArgumentCondition"/>.</summary>
public enum ConditionKind
{
    /// <summary>La proprietà c'è e non è vuota.</summary>
    NonEmpty,
    /// <summary>La proprietà manca o è vuota.</summary>
    Empty,
    /// <summary>La proprietà è una stringa uguale a <see cref="ArgumentCondition.Value"/>.</summary>
    Equals,

    /// <summary>La proprietà è una stringa che corrisponde <b>per intero</b> all'espressione (ancorare con <c>^…$</c>); se manca, non è soddisfatta.</summary>
    Regex,

    /// <summary>La proprietà, se c'è, <b>non</b> corrisponde all'espressione.</summary>
    NotRegex,

    /// <summary>La proprietà (un percorso, assoluto o relativo) sta dentro la cartella di lavoro dell'agente, senza uscirne con <c>..</c> o link simbolici. Manca o è vuota: vale la cartella di lavoro. Senza cartella di lavoro nota non è mai soddisfatta.</summary>
    InWorkspace,
}

/// <summary>Una regola che traduce una tool call in una capability.</summary>
/// <param name="ToolPattern">Nome esatto del tool, o prefisso che termina con <c>*</c> (<c>mcp__geco-calendar__*</c>).</param>
/// <param name="Capability">La capability.</param>
/// <param name="When">Condizioni sugli argomenti (tutte vere); vuote = sempre.</param>
public sealed record ToolMapping(string ToolPattern, string Capability, IReadOnlyList<ArgumentCondition>? When = null);

/// <summary>
/// Il catalogo dei permessi (doc 05 §1.1): quali capability esistono, con quale rischio, e come una tool call diventa una
/// capability. <b>Un tool che nessuna regola riconosce non ha capability: è negato.</b> Le regole si valutano in ordine, la
/// prima che corrisponde decide; la più specifica va scritta per prima.
/// </summary>
public sealed class CapabilityCatalog
{
    private readonly Dictionary<string, CapabilityDefinition> _capabilities;
    private readonly ToolMapping[] _mappings;

    /// <summary>Crea il catalogo, verificando che le regole puntino a capability definite e ben formate.</summary>
    /// <exception cref="ArgumentException">Una regola nomina una capability non definita, o una voce è malformata.</exception>
    public CapabilityCatalog(IEnumerable<CapabilityDefinition> capabilities, IEnumerable<ToolMapping> mappings)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(mappings);

        _capabilities = new Dictionary<string, CapabilityDefinition>(StringComparer.Ordinal);
        foreach (var c in capabilities)
        {
            if (!PermissionSet.IsConcreteCapability(c.Name))
                throw new ArgumentException($"Capability non valida nel catalogo: '{c.Name}'.", nameof(capabilities));
            if (!_capabilities.TryAdd(c.Name, c))
                throw new ArgumentException($"Capability duplicata nel catalogo: '{c.Name}'.", nameof(capabilities));
        }

        _mappings = mappings.ToArray();
        foreach (var m in _mappings)
        {
            if (string.IsNullOrWhiteSpace(m.ToolPattern) || m.ToolPattern == "*")
                throw new ArgumentException($"Regola con un tool troppo largo: '{m.ToolPattern}'.", nameof(mappings));
            if (!_capabilities.ContainsKey(m.Capability))
                throw new ArgumentException($"La regola per '{m.ToolPattern}' nomina la capability sconosciuta '{m.Capability}'.", nameof(mappings));
            foreach (var c in m.When ?? [])
            {
                if (c.Kind is not (ConditionKind.Regex or ConditionKind.NotRegex))
                    continue;
                try { _ = new Regex(c.Value ?? string.Empty, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, ArgumentCondition.RegexTimeout); }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
                {
                    throw new ArgumentException($"La regola per '{m.ToolPattern}' ha un'espressione non valida o non supportata ('{c.Value}').", nameof(mappings));
                }
            }
        }
    }

    /// <summary>La definizione di una capability, o null.</summary>
    public CapabilityDefinition? Find(string capability) => _capabilities.GetValueOrDefault(capability);

    /// <summary>Tutte le capability definite.</summary>
    public IReadOnlyCollection<CapabilityDefinition> Capabilities => _capabilities.Values;

    /// <summary>Le regole tool → capability, nell'ordine in cui si valutano.</summary>
    public IReadOnlyList<ToolMapping> Mappings => _mappings;

    /// <summary>La capability richiesta da una tool call, o null se nessuna regola la riconosce.</summary>
    public CapabilityDefinition? Resolve(string toolName, JsonElement input, string? workspaceRoot = null, IReadOnlyDictionary<string, string>? resolvedPaths = null)
    {
        if (string.IsNullOrWhiteSpace(toolName))
            return null;
        foreach (var m in _mappings)
        {
            if (!ToolMatches(m.ToolPattern, toolName))
                continue;
            if (m.When is { Count: > 0 } && !m.When.All(c => c.Matches(input, workspaceRoot, resolvedPaths)))
                continue;
            return _capabilities[m.Capability];
        }
        return null;
    }

    private static bool ToolMatches(string pattern, string tool) =>
        pattern.EndsWith('*') ? tool.StartsWith(pattern[..^1], StringComparison.Ordinal) : string.Equals(pattern, tool, StringComparison.Ordinal);
}
