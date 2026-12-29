using System.Collections;
using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.ControlPlane;

/// <summary>
/// I repository noti ai workspace: quelli della configurazione e quelli dei reparti (nome logico <c>&lt;reparto&gt;-&lt;repo&gt;</c>), letti a ogni richiesta, così un reparto creato mentre
/// il control plane gira è subito utilizzabile. La configurazione ha la precedenza (un reparto non può oscurare un repository configurato dal CEO).
/// </summary>
public sealed class LiveRepositories(IReadOnlyDictionary<string, string> configured, TenantStore tenants) : IReadOnlyDictionary<string, string>
{
    private Dictionary<string, string> Snapshot()
    {
        var map = new Dictionary<string, string>(configured, StringComparer.Ordinal);
        foreach (var tenant in tenants.All())
            foreach (var repo in tenant.Repositories)
                map.TryAdd($"{tenant.Id}-{repo.Id}", repo.Path);
        return map;
    }

    /// <inheritdoc />
    public string this[string key] => Snapshot()[key];

    /// <inheritdoc />
    public IEnumerable<string> Keys => Snapshot().Keys;

    /// <inheritdoc />
    public IEnumerable<string> Values => Snapshot().Values;

    /// <inheritdoc />
    public int Count => Snapshot().Count;

    /// <inheritdoc />
    public bool ContainsKey(string key) => Snapshot().ContainsKey(key);

    /// <inheritdoc />
    public bool TryGetValue(string key, out string value) => Snapshot().TryGetValue(key, out value!);

    /// <inheritdoc />
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => Snapshot().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
