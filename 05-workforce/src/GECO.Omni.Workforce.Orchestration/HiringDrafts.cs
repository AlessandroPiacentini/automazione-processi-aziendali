using System.Security.Cryptography;
using System.Text;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>
/// Le bozze di assunzione validate (<c>preview_hire</c>): il manifest esatto che il CEO ha letto nella lettera d'assunzione. Si identificano con l'hash del contenuto (16 caratteri esadecimali):
/// approvare «la bozza X» significa approvare esattamente quel manifest, che non si può cambiare dopo (un contenuto diverso ha un altro id). Una bozza appartiene al tenant che l'ha creata
/// (ORG-8) e scade dopo sette giorni. Stanno su file, così un'approvazione data dopo un riavvio vale ancora.
/// </summary>
public sealed class HiringDrafts
{
    /// <summary>Per quanto una bozza resta valida.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private readonly string _directory;
    private readonly TimeProvider _time;

    /// <summary>Usa la cartella indicata (creata se manca).</summary>
    public HiringDrafts(string directory, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        _time = time ?? TimeProvider.System;
        Directory.CreateDirectory(_directory);
    }

    /// <summary>L'id di un manifest: l'hash del suo contenuto.</summary>
    public static string IdOf(string manifestYaml) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(manifestYaml)))[..16];

    /// <summary>Salva la bozza per il tenant e ne restituisce l'id.</summary>
    public string Save(string tenant, string manifestYaml)
    {
        var id = IdOf(manifestYaml);
        File.WriteAllText(PathFor(tenant, id), manifestYaml, new UTF8Encoding(false));
        File.WriteAllText(PathFor(tenant, id) + ".at", _time.GetUtcNow().ToString("O", System.Globalization.CultureInfo.InvariantCulture), new UTF8Encoding(false)); // la scadenza usa l'orologio del sistema, non la data del file
        return id;
    }

    /// <summary>La bozza del tenant, se esiste, è ben formata nell'id e non è scaduta.</summary>
    public string? Get(string tenant, string id)
    {
        if (id.Length != 16 || !id.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')))
            return null;
        var file = PathFor(tenant, id);
        var stamp = file + ".at";
        if (!File.Exists(file) || !File.Exists(stamp) || !DateTimeOffset.TryParse(File.ReadAllText(stamp), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var created)
            || _time.GetUtcNow() - created > Lifetime)
            return null;
        var yaml = File.ReadAllText(file);
        return IdOf(yaml) == id ? yaml : null; // un file alterato non è più quella bozza
    }

    private string PathFor(string tenant, string id) => Path.Combine(_directory, tenant + "_" + id + ".yaml");
}
