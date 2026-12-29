using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace GECO.Omni.Workforce.Registry;

/// <summary>Di chi è il reparto.</summary>
public enum TenantKind
{
    /// <summary>Del CEO o di un suo progetto (GECO): stessa fiducia del tenant personale.</summary>
    Internal,

    /// <summary>Di un cliente: dati e credenziali di terzi. La shell di un suo agente richiede la separazione per utente del sistema operativo (ADR-013 §6).</summary>
    Client,
}

/// <summary>Come è separato l'utente dei processi del reparto da quello del control plane.</summary>
public enum TenantIsolation
{
    /// <summary>Stesso utente del control plane: ammesso solo per i reparti interni.</summary>
    None,

    /// <summary>Utente del sistema operativo dedicato al reparto, senza accesso ai dati degli altri tenant (da predisporre fuori dal codice).</summary>
    OsUser,
}

/// <summary>Il ciclo di vita di un reparto: nessun lavoro finché il CEO non ha letto il report di onboarding (doc 12 §4).</summary>
public enum TenantStatus
{
    /// <summary>Creato: gli agenti sono in prova e nessun task entra.</summary>
    Created,

    /// <summary>In onboarding: il Knowledge Keeper analizza il codice e il Test Runner registra la baseline. Si accettano solo i compiti del CEO.</summary>
    Onboarding,

    /// <summary>Operativo: il CEO ha dato il via, il reparto accetta lavoro.</summary>
    Operational,
}

/// <summary>Un comando di build/test del reparto. È scritto dal CEO nella configurazione, mai da un agente.</summary>
/// <param name="Id">Il nome logico del repository (usato dalle bozze di lavoro).</param>
/// <param name="Path">Il percorso del repository sulla macchina che lo ospita.</param>
/// <param name="BaseBranch">Il ramo su cui si unisce (default <c>main</c>).</param>
/// <param name="BuildCommand">Compila. Vuoto = non previsto.</param>
/// <param name="TestCommand">Esegue tutta la suite. Può contenere <c>{results}</c>: una cartella dove scrivere TRX o JUnit XML.</param>
/// <param name="AcceptanceCommand">Esegue i test di accettazione del Test Designer (anche <c>{results}</c>). Vuoto = non previsti.</param>
/// <param name="CoverageCommand">Esegue i test misurando la copertura; deve scrivere un file Cobertura in <c>{results}</c>. Vuoto = non misurabile.</param>
public sealed record RepositoryDefinition(string Id, string Path, string BaseBranch = "main", string? BuildCommand = null, string? TestCommand = null, string? AcceptanceCommand = null, string? CoverageCommand = null);

/// <summary>Un reparto (tenant): isolamento di credenziali, memoria, workspace, audit e budget.</summary>
public sealed class TenantDefinition
{
    /// <summary>L'id del tenant (minuscolo, cifre e trattini).</summary>
    [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

    /// <summary>Il nome leggibile.</summary>
    [JsonPropertyName("nome")] public string Nome { get; init; } = string.Empty;

    /// <summary>Di chi è.</summary>
    [JsonPropertyName("tipo")] public TenantKind Kind { get; init; }

    /// <summary>Separazione dei processi.</summary>
    [JsonPropertyName("isolamento")] public TenantIsolation Isolation { get; init; }

    /// <summary>Dove si trova nel percorso di onboarding.</summary>
    [JsonPropertyName("stato")] public TenantStatus Status { get; init; }

    /// <summary>Descrizione dello stack (testo libero, finisce nelle istruzioni degli agenti).</summary>
    [JsonPropertyName("stack")] public string Stack { get; init; } = string.Empty;

    /// <summary>I repository del reparto.</summary>
    [JsonPropertyName("repository")] public List<RepositoryDefinition> Repositories { get; init; } = [];

    /// <summary>Regole di branching del cliente (testo libero, per gli agenti).</summary>
    [JsonPropertyName("regole_branch")] public string BranchRules { get; init; } = string.Empty;

    /// <summary>Soglia di copertura sulle righe modificate (0 = non richiesta).</summary>
    [JsonPropertyName("copertura_minima")] public int CoverageMinimum { get; init; } = 70;

    /// <summary>I ruoli del reparto: nome del ruolo (<c>pm</c>, <c>techlead</c>, <c>knowledge</c>, <c>testdesigner</c>, <c>testrunner</c>, <c>security</c>, <c>dev1</c>…) → id dell'agente.</summary>
    [JsonPropertyName("ruoli")] public Dictionary<string, string> Roles { get; init; } = new(StringComparer.Ordinal);

    /// <summary>Quanti sviluppatori ha il reparto.</summary>
    [JsonPropertyName("sviluppatori")] public int Developers { get; init; } = 1;
}

/// <summary>I reparti su file (uno per tenant, scrittura atomica). Il CEO li crea; nessun agente li modifica.</summary>
public sealed class TenantStore
{
    private static readonly Regex IdPattern = new("^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    private readonly string _directory;

    /// <summary>Usa la cartella indicata.</summary>
    public TenantStore(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
    }

    /// <summary>Vero se l'id ha la forma di un tenant.</summary>
    public static bool IsValidId(string id) => !string.IsNullOrEmpty(id) && id.Length <= 40 && IdPattern.IsMatch(id);

    /// <summary>Tutti i reparti salvati.</summary>
    public IReadOnlyList<TenantDefinition> All()
    {
        if (!Directory.Exists(_directory))
            return [];
        var list = new List<TenantDefinition>();
        foreach (var file in Directory.GetFiles(_directory, "*.json").OrderBy(f => f, StringComparer.Ordinal))
            list.Add(JsonSerializer.Deserialize<TenantDefinition>(File.ReadAllText(file), Options) ?? throw new InvalidDataException($"{Path.GetFileName(file)} è vuoto."));
        return list;
    }

    /// <summary>Un reparto, se esiste.</summary>
    public TenantDefinition? Find(string id)
    {
        if (!IsValidId(id))
            return null;
        var file = FileFor(id);
        return File.Exists(file) ? JsonSerializer.Deserialize<TenantDefinition>(File.ReadAllText(file), Options) : null;
    }

    /// <summary>Salva (crea o sostituisce) il reparto.</summary>
    public void Save(TenantDefinition tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        if (!IsValidId(tenant.Id))
            throw new ArgumentException($"Id di tenant non valido: '{tenant.Id}'.", nameof(tenant));
        Directory.CreateDirectory(_directory);
        var file = FileFor(tenant.Id);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(tenant, Options), new UTF8Encoding(false));
        File.Move(temp, file, overwrite: true);
    }

    private string FileFor(string id) => Path.Combine(_directory, id + ".json");
}

/// <summary>Il cancello del lavoro: un reparto «Created» non riceve né task né deleghe.</summary>
public sealed class TenantWorkGate(TenantStore tenants) : ITenantWorkGate
{
    /// <inheritdoc />
    public string? RejectWork(string tenant) =>
        tenants.Find(tenant) is { Status: TenantStatus.Created }
            ? "Il reparto è appena stato creato: nessun lavoro entra finché il CEO non ne avvia l'onboarding (/reparto avvia)."
            : null;
}

/// <summary>Regole che legano gli agenti al tipo di reparto.</summary>
public static class TenantRules
{
    /// <summary>Gli errori: un agente di un reparto cliente con la shell, senza separazione per utente del sistema operativo.</summary>
    /// <param name="manifests">Gli agenti da controllare.</param>
    /// <param name="tenants">I reparti noti.</param>
    public static List<string> Check(IEnumerable<AgentManifest> manifests, IReadOnlyList<TenantDefinition> tenants)
    {
        var errors = new List<string>();
        foreach (var m in manifests)
        {
            var tenant = tenants.FirstOrDefault(t => t.Id == m.Tenant);
            if (tenant is not { Kind: TenantKind.Client, Isolation: TenantIsolation.None })
                continue;
            var hasShell = (m.Tool.Bash is { } bash && bash.ValueKind != System.Text.Json.JsonValueKind.False && bash.ValueKind != System.Text.Json.JsonValueKind.Null)
                           || m.Permessi.Consentiti.Concat(m.Permessi.Approvazione).Any(c => c.StartsWith("shell.", StringComparison.Ordinal));
            if (hasShell)
                errors.Add($"{m.Id}: il reparto cliente '{tenant.Id}' non ha la separazione per utente del sistema operativo, quindi nessun agente può avere la shell (ADR-013 §6).");
        }
        return errors;
    }
}
