using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GECO.Omni.Istruttoria;

namespace GECO.Omni.Cqs.Server.Registro;

/// <summary>
/// ADR-07: "quale configurazione ha prodotto questo esito" — calcolata all'avvio di ogni esecuzione,
/// salvata su <c>EsecuzioneEntity.ImprontaConfigurazioneJson</c> (Istruttoria.Persistenza §6) PRIMA di
/// eseguire l'orchestratore, così resta anche se l'esecuzione poi fallisce.
/// </summary>
public sealed record ImprontaConfigurazioneDto(
    string DefinizioneId,
    string ImprontaDefinizione,      // SHA-256 esadecimale del file YAML della definizione + del catalogo comune
    string? ImprontaPolicy,          // PolicyClienteRisolta.Hash (già calcolato da PolicyClienteLoader, ADR-07: "quella già calcolata")
    string ProviderLlm,
    string ModelloLlm,
    string ResidenzaDichiarata,      // F3.6, blocco Onesta: mai più ottimista della configurazione reale — "non dichiarata" se non configurata
    string VersioneProdotto,
    IReadOnlyDictionary<string, string> VersioniPacchettiIstruttoria);

public static class ImprontaConfigurazione
{
    private static readonly string[] AssemblyIstruttoriaDaTracciare =
    [
        "GECO.Omni.Istruttoria.Abstractions",
        "GECO.Omni.Istruttoria.Core",
        "GECO.Omni.Istruttoria.Persistenza",
    ];

    /// <summary>Calcola l'impronta completa. <paramref name="repoRoot"/>/<paramref name="percorsoDefinizioni"/>/<paramref name="percorsoCatalogo"/> sono le stesse opzioni con cui l'host ha risolto la definizione (mai un percorso letterale nuovo, coerente con la regola 6 di CLAUDE.md).</summary>
    public static ImprontaConfigurazioneDto Calcola(
        string repoRoot, string percorsoDefinizioni, string percorsoCatalogo,
        string definizioneId, PolicyClienteRisolta? policy, string providerLlm, string modelloLlm, string residenzaDichiarata)
    {
        var percorsoDefinizione = Path.Combine(repoRoot, percorsoDefinizioni, $"{definizioneId}.yaml");
        var percorsoCatalogoAssoluto = Path.Combine(repoRoot, percorsoCatalogo);

        var testoDefinizione = File.Exists(percorsoDefinizione) ? File.ReadAllText(percorsoDefinizione) : "";
        var testoCatalogo = File.Exists(percorsoCatalogoAssoluto) ? File.ReadAllText(percorsoCatalogoAssoluto) : "";
        var improntaDefinizione = Sha256Di($"definizione={definizioneId}\n---\n{testoDefinizione}\n---catalogo---\n{testoCatalogo}");

        var versioniPacchetti = AssemblyIstruttoriaDaTracciare.ToDictionary(nome => nome, VersioneAssembly);

        return new ImprontaConfigurazioneDto(
            definizioneId, improntaDefinizione, policy?.Hash, providerLlm, modelloLlm, residenzaDichiarata,
            VersioneAssembly(typeof(ImprontaConfigurazione).Assembly.GetName().Name!),
            versioniPacchetti);
    }

    public static string Serializza(ImprontaConfigurazioneDto dto) =>
        JsonSerializer.Serialize(dto, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });

    public static string Sha256Di(string testo) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(testo)));

    /// <summary>MinVer scrive la versione risolta in <see cref="AssemblyInformationalVersionAttribute"/> — fallback a <see cref="AssemblyName.Version"/> se assente (es. in test, dove MinVer non gira).</summary>
    private static string VersioneAssembly(string nomeAssembly)
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == nomeAssembly)
            ?? AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == Assembly.GetExecutingAssembly().GetName().Name);
        if (assembly is null) return "sconosciuta";

        var informativa = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return !string.IsNullOrWhiteSpace(informativa) ? informativa : assembly.GetName().Version?.ToString() ?? "sconosciuta";
    }
}
