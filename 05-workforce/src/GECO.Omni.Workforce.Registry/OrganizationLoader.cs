using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Registry;

/// <summary>L'organizzazione caricata e verificata.</summary>
/// <param name="Catalog">Catalogo dei permessi.</param>
/// <param name="Registry">Registro degli agenti.</param>
/// <param name="Warnings">Avvisi non bloccanti.</param>
public sealed record LoadedOrganization(CapabilityCatalog Catalog, ManifestRegistry Registry, IReadOnlyList<string> Warnings);

/// <summary>Il caricamento dell'organizzazione è fallito: nessun agente è stato caricato.</summary>
public sealed class OrganizationException : Exception
{
    /// <summary>Crea l'eccezione con tutti gli errori trovati.</summary>
    public OrganizationException(IReadOnlyList<string> errors)
        : base("Organizzazione non valida:\n- " + string.Join("\n- ", errors)) => Errors = errors;

    /// <summary>Gli errori trovati.</summary>
    public IReadOnlyList<string> Errors { get; }
}

/// <summary>
/// Carica l'organizzazione da una cartella: <c>_catalogo-permessi.yaml</c> alla radice e un manifest per file in
/// <c>&lt;radice&gt;/&lt;tenant&gt;/*.agent.yaml</c> (doc 05 §2: i manifest in git sono la sorgente di verità). Tutto o niente:
/// se un manifest o una regola dell'organizzazione non torna, l'eccezione elenca <b>tutti</b> i problemi e non si carica nulla.
/// Il tenant di un manifest deve essere quello della sua cartella (un file nella cartella sbagliata è un errore, non un tenant).
/// </summary>
public static class OrganizationLoader
{
    /// <summary>Nome del file del catalogo.</summary>
    public const string CatalogFileName = "_catalogo-permessi.yaml";

    /// <summary>Carica e verifica l'organizzazione.</summary>
    /// <exception cref="OrganizationException">Qualcosa non è valido.</exception>
    public static LoadedOrganization Load(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        var root = Path.GetFullPath(rootDirectory);
        var errors = new List<string>();

        if (!Directory.Exists(root))
            throw new OrganizationException([$"Cartella degli agenti inesistente: {root}"]);

        CapabilityCatalog? catalog = null;
        var catalogPath = Path.Combine(root, CatalogFileName);
        if (!File.Exists(catalogPath))
        {
            errors.Add($"Manca {CatalogFileName} nella radice degli agenti.");
        }
        else
        {
            try { catalog = CapabilityCatalogLoader.Load(File.ReadAllText(catalogPath)); }
            catch (FormatException ex) { errors.Add(ex.Message); }
        }

        var manifests = new List<AgentManifest>();
        foreach (var tenantDir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.Ordinal))
        {
            var tenantName = Path.GetFileName(tenantDir);
            if (!Identifiers.IsValidTenantId(tenantName))
            {
                errors.Add($"Cartella con un nome di tenant non valido: '{tenantName}'.");
                continue;
            }

            foreach (var file in Directory.GetFiles(tenantDir, "*.agent.yaml", SearchOption.TopDirectoryOnly).OrderBy(f => f, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(root, file);
                var parsed = AgentManifestParser.Parse(File.ReadAllText(file));
                if (!parsed.IsValid)
                {
                    errors.AddRange(parsed.Errors.Select(e => $"{rel}: {e}"));
                    continue;
                }
                if (parsed.Manifest!.Tenant != tenantName)
                {
                    errors.Add($"{rel}: il tenant del manifest ('{parsed.Manifest.Tenant}') non è quello della cartella ('{tenantName}').");
                    continue;
                }
                var expected = parsed.Manifest.Id + ".agent.yaml";
                if (!string.Equals(Path.GetFileName(file), expected, StringComparison.Ordinal))
                    errors.Add($"{rel}: il file deve chiamarsi '{expected}'.");
                manifests.Add(parsed.Manifest);
            }
        }

        if (catalog is null || errors.Count > 0)
        {
            if (catalog is not null)
                errors.AddRange(OrgValidator.Validate(manifests, catalog).Errors);
            throw new OrganizationException(errors);
        }

        var validation = OrgValidator.Validate(manifests, catalog);
        if (!validation.IsValid)
            throw new OrganizationException(validation.Errors);
        return new LoadedOrganization(catalog, new ManifestRegistry(manifests), validation.Warnings);
    }
}
