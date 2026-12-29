namespace GECO.Omni.Workforce.Domain;

/// <summary>Cosa dice un <see cref="PermissionSet"/> di una capability, dal più stretto al più largo.</summary>
public enum PermissionOutcome
{
    /// <summary>Negata: in <c>vietati</c> o non coperta da nessuna lista (default deny).</summary>
    Denied = 0,

    /// <summary>Ammessa solo dopo un'approvazione registrata (FR-051, FR-052).</summary>
    RequiresApproval = 1,

    /// <summary>Ammessa senza approvazione.</summary>
    Allowed = 2,
}

/// <summary>
/// I permessi di un agente per capability astratte <c>dominio.azione[_qualificatore]</c> (doc 05 §1.1), nelle tre liste del
/// manifest: <c>consentiti</c>, <c>approvazione</c>, <c>vietati</c>. Una voce è una capability esatta (<c>calendar.read</c>), un
/// prefisso (<c>calendar.*</c>) o <c>*</c> (tutto). Le regole:
/// <list type="number">
/// <item><b>default deny</b>: una capability che nessuna voce copre è negata;</item>
/// <item><b>vince la voce più specifica</b>: una capability esatta batte un prefisso, un prefisso più lungo batte uno più corto,
/// <c>*</c> perde con tutti. Così <c>vietati: ["*"]</c> insieme a <c>consentiti: [calendar.read]</c> vuol dire «solo calendar.read»;</item>
/// <item>a <b>parità di specificità</b> vince la voce più stretta: <c>vietati</c>, poi <c>approvazione</c>, poi <c>consentiti</c>;</item>
/// <item><b>ORG-4</b>: un figlio non ammette nulla più del padre (<see cref="IsWithin"/>).</item>
/// </list>
/// </summary>
public sealed class PermissionSet
{
    private readonly string[] _allowed;
    private readonly string[] _approval;
    private readonly string[] _denied;

    /// <summary>Crea l'insieme dalle tre liste del manifest.</summary>
    /// <exception cref="ArgumentException">Una voce non è <c>dominio.azione</c>, <c>dominio.*</c> o <c>*</c>.</exception>
    public PermissionSet(IEnumerable<string>? allowed, IEnumerable<string>? approval, IEnumerable<string>? denied)
    {
        _allowed = Normalize(allowed, nameof(allowed));
        _approval = Normalize(approval, nameof(approval));
        _denied = Normalize(denied, nameof(denied));
    }

    /// <summary>Nessun permesso: tutto negato.</summary>
    public static PermissionSet None { get; } = new(null, null, null);

    /// <summary>Le voci consentite, come scritte.</summary>
    public IReadOnlyList<string> Allowed => _allowed;

    /// <summary>Le voci con approvazione, come scritte.</summary>
    public IReadOnlyList<string> Approval => _approval;

    /// <summary>Le voci vietate, come scritte.</summary>
    public IReadOnlyList<string> Denied => _denied;

    /// <summary>
    /// Cosa dice l'insieme della capability concreta <paramref name="capability"/>. Una capability malformata o con caratteri
    /// jolly è negata: chi valuta una tool call non deve poter chiedere «tutto».
    /// </summary>
    public PermissionOutcome Evaluate(string? capability) =>
        capability is not null && IsConcrete(capability) ? EvaluateAny(capability) : PermissionOutcome.Denied;

    /// <summary>
    /// ORG-4: vero se nessuna capability è ammessa da questo insieme più di quanto la ammetta <paramref name="parent"/>
    /// (consentita dove il padre chiede approvazione o nega, o con approvazione dove il padre nega). Più stretto del padre
    /// va sempre bene. In <paramref name="violations"/> le regioni di capability in cui il figlio eccede, con i due esiti.
    /// </summary>
    public bool IsWithin(PermissionSet parent, out IReadOnlyList<string> violations)
    {
        ArgumentNullException.ThrowIfNull(parent);

        // L'esito di un insieme è costante su ogni regione delimitata dalle voci: basta provare un rappresentante per
        // ogni voce dei due insiemi (la voce esatta stessa, o un membro «nuovo» di un prefisso che nessuna voce più
        // stretta nomina) e uno per «tutto il resto».
        var found = new List<string>();
        foreach (var (label, probe) in Representatives(this, parent))
        {
            var mine = EvaluateAny(probe);
            var theirs = parent.EvaluateAny(probe);
            if (mine > theirs)
                found.Add($"{label}: figlio {mine}, padre {theirs}");
        }

        violations = found;
        return found.Count == 0;
    }

    private PermissionOutcome EvaluateAny(string capability)
    {
        var best = -1;
        var outcome = PermissionOutcome.Denied; // default deny
        Consider(_denied, PermissionOutcome.Denied);
        Consider(_approval, PermissionOutcome.RequiresApproval);
        Consider(_allowed, PermissionOutcome.Allowed);
        return outcome;

        void Consider(string[] list, PermissionOutcome candidate)
        {
            foreach (var pattern in list)
            {
                if (!Covers(pattern, capability))
                    continue;
                var s = Specificity(pattern);
                // Più specifica vince; a parità resta la prima vista, e le liste si guardano dalla più stretta.
                if (s > best)
                {
                    best = s;
                    outcome = candidate;
                }
            }
        }
    }

    /// <summary>Esatta &gt; prefisso più lungo &gt; prefisso più corto &gt; <c>*</c>.</summary>
    private static int Specificity(string pattern) =>
        pattern == "*" ? 0 : pattern.EndsWith(".*", StringComparison.Ordinal) ? 1 + pattern.Length : int.MaxValue;

    private static bool Covers(string pattern, string capability)
    {
        if (pattern == "*")
            return true;
        if (pattern.EndsWith(".*", StringComparison.Ordinal))
            return capability.StartsWith(pattern[..^1], StringComparison.Ordinal);
        return string.Equals(pattern, capability, StringComparison.Ordinal);
    }

    private static IEnumerable<(string Label, string Probe)> Representatives(PermissionSet a, PermissionSet b)
    {
        // Un segmento che nessuna voce può contenere (non è un carattere ammesso nelle voci): un membro nuovo del prefisso.
        const string fresh = "\u0001";
        yield return ("tutto il resto (*)", fresh + "." + fresh);
        foreach (var pattern in a.AllPatterns().Concat(b.AllPatterns()).Distinct(StringComparer.Ordinal))
        {
            if (pattern == "*")
                continue;
            if (pattern.EndsWith(".*", StringComparison.Ordinal))
                yield return (pattern, pattern[..^1] + fresh);
            else
                yield return (pattern, pattern);
        }
    }

    private IEnumerable<string> AllPatterns() => _allowed.Concat(_approval).Concat(_denied);

    /// <summary>Vero se <paramref name="capability"/> è una capability concreta ben formata (<c>dominio.azione</c>, senza caratteri jolly).</summary>
    public static bool IsConcreteCapability(string? capability) => capability is not null && IsConcrete(capability);

    private static bool IsConcrete(string capability) => !capability.Contains('*', StringComparison.Ordinal) && IsWellFormed(capability);

    private static bool IsWellFormed(string item)
    {
        if (item == "*")
            return true;
        var isPrefix = item.EndsWith(".*", StringComparison.Ordinal);
        var body = isPrefix ? item[..^2] : item;
        var segments = body.Split('.');
        var segmentsOk = segments.All(s => s.Length > 0 && s.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_' or '-'));
        // Una capability esatta ha almeno dominio e azione; un prefisso ha almeno il dominio.
        return segmentsOk && (isPrefix || segments.Length >= 2);
    }

    private static string[] Normalize(IEnumerable<string>? items, string paramName)
    {
        var list = (items ?? []).Select(i => i?.Trim() ?? string.Empty).ToArray();
        foreach (var i in list)
            if (!IsWellFormed(i))
                throw new ArgumentException($"Voce di permesso non valida: '{i}' (attese 'dominio.azione', 'dominio.*' o '*').", paramName);
        return list.Distinct(StringComparer.Ordinal).ToArray();
    }
}
