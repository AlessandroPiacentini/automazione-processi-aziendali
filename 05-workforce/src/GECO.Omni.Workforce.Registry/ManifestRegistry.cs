using GECO.Omni.Workforce.Domain;

namespace GECO.Omni.Workforce.Registry;

/// <summary>
/// <see cref="IAgentRegistry"/> costruito dai manifest già verificati da <see cref="OrgValidator"/>. Ogni stato è uno <b>snapshot immutabile</b>: un cambio (un'assunzione, un
/// cambio di stato del CEO) lo sostituisce per intero e in un colpo solo con <see cref="Replace"/> (mai agenti a metà), e tutti i componenti che tengono questo oggetto vedono il
/// nuovo stato subito. Chi legge una volta sola ottiene sempre un insieme coerente.
/// </summary>
public sealed class ManifestRegistry : IAgentRegistry
{
    private sealed record Snapshot(Dictionary<(string Tenant, string Id), AgentRecord> Records, Dictionary<(string Tenant, string Id), AgentManifest> Manifests);

    private volatile Snapshot _snapshot;

    /// <summary>Costruisce il registro.</summary>
    /// <exception cref="ArgumentException">I manifest non sono stati verificati o hanno id duplicati.</exception>
    public ManifestRegistry(IEnumerable<AgentManifest> manifests)
    {
        ArgumentNullException.ThrowIfNull(manifests);
        _snapshot = Build(manifests);
    }

    /// <summary>
    /// Sostituisce l'intero organigramma con questi manifest (già verificati da <see cref="OrgValidator"/>). Atomico: chi sta leggendo vede o il vecchio insieme o il nuovo, mai una via di mezzo.
    /// </summary>
    /// <exception cref="ArgumentException">Manifest con id duplicati.</exception>
    public void Replace(IEnumerable<AgentManifest> manifests)
    {
        ArgumentNullException.ThrowIfNull(manifests);
        _snapshot = Build(manifests);
    }

    private static Snapshot Build(IEnumerable<AgentManifest> manifests)
    {
        var byKey = new Dictionary<(string, string), AgentManifest>();
        foreach (var m in manifests)
        {
            if (!byKey.TryAdd((m.Tenant, m.Id), m))
                throw new ArgumentException($"Manifest duplicato: {m.Tenant}/{m.Id}.", nameof(manifests));
        }

        var records = new Dictionary<(string, string), AgentRecord>();
        foreach (var m in byKey.Values)
        {
            records[(m.Tenant, m.Id)] = new AgentRecord(
                Identifiers.Identity(m.Id, m.Tenant),
                m.Livello,
                m.RiportaA,
                m.State,
                m.Permessi.Consentiti.Select(p => p.Trim()).ToList(),
                m.Permessi.Approvazione.Select(p => p.Trim()).ToList(),
                m.Permessi.Vietati.Select(p => p.Trim()).ToList(),
                m.Budget.TokenGiorno,
                // una relazione laterale verso un agente che non esiste non conta: ORG-2 la vuole in entrambi i manifest
                m.RelazioniLaterali.Where(l => byKey.ContainsKey((m.Tenant, l))).ToList(),
                m.InputEsterni,
                m.TaskTimeout,
                m.Runtime.MaxTurniPerTask);
        }
        return new Snapshot(records, byKey);
    }

    /// <inheritdoc />
    public AgentRecord? Find(string tenant, string agentId) =>
        tenant is not null && agentId is not null && _snapshot.Records.TryGetValue((tenant, agentId), out var r) ? r : null;

    /// <inheritdoc />
    public IReadOnlyList<AgentRecord> List(string tenant) =>
        _snapshot.Records.Where(kv => kv.Key.Tenant == tenant).Select(kv => kv.Value).OrderBy(r => r.Identity.AgentId, StringComparer.Ordinal).ToList();

    /// <summary>Il manifest di un agente (per il Provisioner).</summary>
    public AgentManifest? FindManifest(string tenant, string agentId) =>
        _snapshot.Manifests.TryGetValue((tenant, agentId), out var m) ? m : null;

    /// <summary>Tutti i manifest.</summary>
    public IReadOnlyCollection<AgentManifest> Manifests => _snapshot.Manifests.Values;
}
