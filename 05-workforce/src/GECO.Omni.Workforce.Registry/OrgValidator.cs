using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Registry;

/// <summary>Esito della verifica dell'organizzazione.</summary>
/// <param name="Errors">Ciò che impedisce di caricare l'organizzazione.</param>
/// <param name="Warnings">Ciò che va letto ma non blocca (es. relazioni laterali verso agenti che non esistono ancora).</param>
public sealed record OrgValidationResult(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    /// <summary>Vero se non ci sono errori.</summary>
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Le regole dell'organizzazione sull'insieme dei manifest (doc 04 §2), verificate prima che un agente esista:
/// id unici per tenant, il responsabile esiste nello stesso tenant, nessun ciclo (ORG-1..3 le applica il bus, qui si garantisce
/// che l'albero sia un albero), <b>ORG-4</b> permessi del figlio contenuti in quelli del padre, <b>ORG-5</b> la somma dei budget dei
/// riporti entro il budget del padre, permessi ben formati, nessun <c>*</c> fra i consentiti, nessuna capability critica
/// consentita senza approvazione. Un manifest che infrange una regola impedisce il caricamento dell'intera organizzazione.
/// </summary>
public static class OrgValidator
{
    /// <summary>Verifica l'insieme dei manifest.</summary>
    public static OrgValidationResult Validate(IReadOnlyCollection<AgentManifest> manifests, CapabilityCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(manifests);
        ArgumentNullException.ThrowIfNull(catalog);
        var errors = new List<string>();
        var warnings = new List<string>();

        var byKey = new Dictionary<(string Tenant, string Id), AgentManifest>();
        foreach (var m in manifests)
        {
            if (!byKey.TryAdd((m.Tenant, m.Id), m))
                errors.Add($"{Label(m)}: id duplicato nel tenant.");
        }

        var permissions = new Dictionary<(string, string), PermissionSet>();
        foreach (var m in byKey.Values)
        {
            try
            {
                permissions[(m.Tenant, m.Id)] = new PermissionSet(m.Permessi.Consentiti, m.Permessi.Approvazione, m.Permessi.Vietati);
            }
            catch (ArgumentException ex)
            {
                errors.Add($"{Label(m)}: {ex.Message}");
            }
            CheckPermissionLists(m, catalog, errors);
            CheckHierarchyShape(m, byKey, errors);
            foreach (var lateral in m.RelazioniLaterali)
            {
                if (!byKey.ContainsKey((m.Tenant, lateral)))
                    warnings.Add($"{Label(m)}: relazione laterale con '{lateral}', che non esiste (ancora) nel tenant: resta inattiva.");
            }
        }

        CheckCycles(byKey, errors);
        CheckInheritance(byKey, permissions, catalog, errors);
        CheckBudgets(byKey, errors);
        return new OrgValidationResult(errors, warnings);
    }

    private static string Label(AgentManifest m) => $"{m.Tenant}/{m.Id}";

    private static void CheckPermissionLists(AgentManifest m, CapabilityCatalog catalog, List<string> errors)
    {
        if (m.Permessi.Consentiti.Any(c => c.Trim() == "*"))
            errors.Add($"{Label(m)}: '*' fra i consentiti non è ammesso (default deny: si elencano le capability).");
        if (m.Permessi.Approvazione.Any(c => c.Trim() == "*"))
            errors.Add($"{Label(m)}: '*' fra le capability con approvazione non è ammesso.");

        foreach (var entry in m.Permessi.Consentiti.Concat(m.Permessi.Approvazione).Select(c => c.Trim()))
        {
            if (entry == "*")
                continue;
            if (PermissionSet.IsConcreteCapability(entry))
            {
                if (catalog.Find(entry) is null)
                    errors.Add($"{Label(m)}: la capability '{entry}' non è nel catalogo dei permessi.");
            }
            else if (entry.EndsWith(".*", StringComparison.Ordinal))
            {
                var prefix = entry[..^1];
                if (!catalog.Capabilities.Any(c => c.Name.StartsWith(prefix, StringComparison.Ordinal)))
                    errors.Add($"{Label(m)}: '{entry}' non corrisponde a nessuna capability del catalogo.");
            }
        }

        foreach (var entry in m.Permessi.Consentiti.Select(c => c.Trim()))
        {
            if (catalog.Find(entry) is { Risk: CapabilityRisk.Critical })
                errors.Add($"{Label(m)}: '{entry}' è critica: non può stare fra i consentiti, solo con approvazione.");
            else if (entry.EndsWith(".*", StringComparison.Ordinal))
            {
                var prefix = entry[..^1];
                foreach (var critical in catalog.Capabilities.Where(c => c.Risk == CapabilityRisk.Critical && c.Name.StartsWith(prefix, StringComparison.Ordinal)))
                    errors.Add($"{Label(m)}: '{entry}' comprende la capability critica '{critical.Name}': non può essere consentita senza approvazione.");
            }
        }
    }

    private static void CheckHierarchyShape(AgentManifest m, Dictionary<(string Tenant, string Id), AgentManifest> byKey, List<string> errors)
    {
        if (m.RiportaA is null)
        {
            if (m.Livello != "direttore")
                errors.Add($"{Label(m)}: solo il direttore riporta al CEO; gli altri hanno 'riporta_a'.");
            return;
        }
        if (m.RiportaA == m.Id)
            errors.Add($"{Label(m)}: riporta a sé stesso.");
        else if (!byKey.ContainsKey((m.Tenant, m.RiportaA)))
            errors.Add($"{Label(m)}: il responsabile '{m.RiportaA}' non esiste nel tenant '{m.Tenant}' (ORG-8: niente responsabili di un altro tenant).");
    }

    private static void CheckCycles(Dictionary<(string Tenant, string Id), AgentManifest> byKey, List<string> errors)
    {
        foreach (var start in byKey.Values)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { start.Id };
            var current = start;
            while (current.RiportaA is { } up && byKey.TryGetValue((current.Tenant, up), out var parent))
            {
                if (!seen.Add(parent.Id))
                {
                    errors.Add($"{Label(start)}: la catena dei responsabili ha un ciclo (passa da '{parent.Id}').");
                    break;
                }
                current = parent;
            }
        }
    }

    private static void CheckInheritance(Dictionary<(string Tenant, string Id), AgentManifest> byKey, Dictionary<(string, string), PermissionSet> permissions, CapabilityCatalog catalog, List<string> errors)
    {
        foreach (var child in byKey.Values.Where(c => c.RiportaA is not null && c.RiportaA != c.Id))
        {
            if (!permissions.TryGetValue((child.Tenant, child.Id), out var childSet) || !permissions.TryGetValue((child.Tenant, child.RiportaA!), out var parentSet))
                continue;
            if (!childSet.IsWithin(parentSet, out var violations))
                errors.Add($"{Label(child)}: ORG-4 violata, ha più permessi del responsabile '{child.RiportaA}': {string.Join("; ", violations)}.");

            // Le capability di base (comunicare con il CEO) valgono per tutti salvo un divieto scritto apposta: se il padre le vieta apposta e il figlio no,
            // il figlio avrebbe più del padre. IsWithin non le conosce (sono una regola del catalogo, non una voce del manifest).
            var parentManifest = byKey[(child.Tenant, child.RiportaA!)];
            foreach (var capability in catalog.Capabilities.Where(c => c.Baseline))
            {
                if (ExplicitlyDenied(parentManifest, capability.Name) && !ExplicitlyDenied(child, capability.Name))
                    errors.Add($"{Label(child)}: ORG-4 violata, '{capability.Name}' è vietata apposta al responsabile '{child.RiportaA}' ma non a lui.");
            }
        }
    }

    private static bool ExplicitlyDenied(AgentManifest m, string capability) =>
        m.Permessi.Vietati.Select(d => d.Trim()).Any(d => d != "*" && (d == capability || (d.EndsWith(".*", StringComparison.Ordinal) && capability.StartsWith(d[..^1], StringComparison.Ordinal))));

    private static void CheckBudgets(Dictionary<(string Tenant, string Id), AgentManifest> byKey, List<string> errors)
    {
        foreach (var group in byKey.Values.Where(c => c.RiportaA is not null).GroupBy(c => (c.Tenant, Parent: c.RiportaA!)))
        {
            if (!byKey.TryGetValue((group.Key.Tenant, group.Key.Parent), out var parent))
                continue;
            var sum = group.Sum(c => c.Budget.TokenGiorno);
            if (sum > parent.Budget.TokenGiorno)
                errors.Add($"{Label(parent)}: ORG-5 violata, i riporti hanno {sum} token/giorno in totale, il budget del responsabile è {parent.Budget.TokenGiorno}.");
        }
    }
}
