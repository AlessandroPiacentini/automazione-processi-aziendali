using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Omni.Workforce.Registry;

/// <summary>
/// La richiesta di un reparto, scritta dal CEO come file JSON (<c>org/requests/&lt;id&gt;.json</c>): comandi e percorsi sono configurazione, non testo di una chat, e non passano mai da un agente.
/// </summary>
public sealed class DepartmentRequest
{
    /// <summary>Nome leggibile.</summary>
    [JsonPropertyName("nome")] public string Nome { get; init; } = string.Empty;

    /// <summary><c>interno</c> (progetti GECO) o <c>cliente</c>.</summary>
    [JsonPropertyName("tipo")] public string Tipo { get; init; } = "interno";

    /// <summary><c>nessuno</c> o <c>utente_os</c>.</summary>
    [JsonPropertyName("isolamento")] public string Isolamento { get; init; } = "nessuno";

    /// <summary>Stack.</summary>
    [JsonPropertyName("stack")] public string Stack { get; init; } = string.Empty;

    /// <summary>Il repository.</summary>
    [JsonPropertyName("repository")] public RepositoryRequest Repository { get; init; } = new();

    /// <summary>Regole di branching.</summary>
    [JsonPropertyName("regole_branch")] public string RegoleBranch { get; init; } = string.Empty;

    /// <summary>Sviluppatori iniziali.</summary>
    [JsonPropertyName("sviluppatori")] public int Sviluppatori { get; init; } = 1;

    /// <summary>Token al giorno del reparto.</summary>
    [JsonPropertyName("budget")] public long Budget { get; init; } = 1_000_000;

    /// <summary>Copertura minima sulle righe modificate.</summary>
    [JsonPropertyName("copertura_minima")] public int CoperturaMinima { get; init; } = 70;

    /// <summary>Il repository del reparto e i suoi comandi.</summary>
    public sealed class RepositoryRequest
    {
        /// <summary>Id logico.</summary>
        [JsonPropertyName("id")] public string Id { get; init; } = string.Empty;

        /// <summary>Percorso sulla macchina.</summary>
        [JsonPropertyName("percorso")] public string Percorso { get; init; } = string.Empty;

        /// <summary>Ramo base.</summary>
        [JsonPropertyName("ramo_base")] public string RamoBase { get; init; } = "main";

        /// <summary>Compila.</summary>
        [JsonPropertyName("build")] public string? Build { get; init; }

        /// <summary>Suite completa (<c>{results}</c> = cartella dei risultati TRX/JUnit).</summary>
        [JsonPropertyName("test")] public string? Test { get; init; }

        /// <summary>Test di accettazione.</summary>
        [JsonPropertyName("accettazione")] public string? Accettazione { get; init; }

        /// <summary>Copertura (scrive Cobertura in <c>{results}</c>).</summary>
        [JsonPropertyName("copertura")] public string? Copertura { get; init; }
    }

    /// <summary>Legge e converte il file di richiesta.</summary>
    /// <param name="tenantId">L'id del reparto (dal nome del file).</param>
    /// <param name="json">Il contenuto.</param>
    public static (DepartmentParameters? Parameters, IReadOnlyList<string> Errors) Parse(string tenantId, string json)
    {
        DepartmentRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<DepartmentRequest>(json, new JsonSerializerOptions { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow });
        }
        catch (JsonException ex)
        {
            return (null, [$"File di richiesta non valido: {ex.Message}"]);
        }
        if (request is null)
            return (null, ["File di richiesta vuoto."]);
        var kind = request.Tipo switch { "interno" => TenantKind.Internal, "cliente" => TenantKind.Client, _ => (TenantKind?)null };
        var isolation = request.Isolamento switch { "nessuno" => TenantIsolation.None, "utente_os" => TenantIsolation.OsUser, _ => (TenantIsolation?)null };
        if (kind is null || isolation is null)
            return (null, ["tipo è «interno» o «cliente»; isolamento è «nessuno» o «utente_os»."]);
        var repo = request.Repository;
        return (new DepartmentParameters(tenantId, request.Nome, kind.Value, isolation.Value, request.Stack,
            new RepositoryDefinition(repo.Id, repo.Percorso, repo.RamoBase, repo.Build, repo.Test, repo.Accettazione, repo.Copertura), request.RegoleBranch, request.Sviluppatori, request.Budget, request.CoperturaMinima), []);
    }
}
