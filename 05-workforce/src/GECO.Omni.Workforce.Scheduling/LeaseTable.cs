namespace GECO.Omni.Workforce.Scheduling;

/// <summary>Un lock ottenuto.</summary>
/// <param name="Key">Risorsa (<c>browser:node.pc-fisso:profilo-personale</c>).</param>
/// <param name="Owner">Chi lo tiene (id del task).</param>
/// <param name="ExpiresAt">Quando scade se non lo si rinnova.</param>
public sealed record Lease(string Key, string Owner, DateTimeOffset ExpiresAt);

/// <summary>
/// Lock con lease per le risorse condivise (doc 06 §5): il browser di un nodo/profilo, la GPU. Una risorsa ha una <b>capacità</b> (quante sessioni insieme: per
/// il browser, <c>sessioni_browser_parallele</c>); chi la occupa ha un lease che scade se non lo rinnova (ogni 60 s): un nodo che cade non tiene il browser per sempre.
/// Il test con più sessioni su Chrome ha mostrato che due sessioni sullo stesso profilo si pestano i piedi: per quello esiste.
/// </summary>
public sealed class LeaseTable
{
    /// <summary>Durata di un lease e intervallo di rinnovo atteso (rinnovo ogni 60 s, scadenza a tre intervalli).</summary>
    public static readonly TimeSpan RenewInterval = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private readonly Dictionary<string, List<Lease>> _leases = new(StringComparer.Ordinal);

    /// <summary>Occupa la risorsa per <paramref name="owner"/>. Restituisce il lease, o null se la capacità è piena. Chiamarlo di nuovo per lo stesso titolare rinnova.</summary>
    public Lease? TryAcquire(string key, int capacity, string owner, TimeSpan ttl, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        if (ttl <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(ttl));

        lock (_gate)
        {
            var list = Live(key, now);
            var existing = list.FindIndex(l => l.Owner == owner);
            if (existing >= 0)
            {
                list[existing] = list[existing] with { ExpiresAt = now + ttl };
                return list[existing];
            }
            if (list.Count >= capacity)
                return null;
            var lease = new Lease(key, owner, now + ttl);
            list.Add(lease);
            return lease;
        }
    }

    /// <summary>Rinnova il lease di <paramref name="owner"/>. Falso se nel frattempo è scaduto (e qualcun altro può averlo preso).</summary>
    public bool Renew(string key, string owner, TimeSpan ttl, DateTimeOffset now)
    {
        lock (_gate)
        {
            var list = Live(key, now);
            var i = list.FindIndex(l => l.Owner == owner);
            if (i < 0)
                return false;
            list[i] = list[i] with { ExpiresAt = now + ttl };
            return true;
        }
    }

    /// <summary>Rilascia il lease (fine del task).</summary>
    public void Release(string key, string owner)
    {
        lock (_gate)
        {
            if (_leases.TryGetValue(key, out var list))
                list.RemoveAll(l => l.Owner == owner);
        }
    }

    /// <summary>Rilascia tutti i lease di un titolare (task caduto, nodo perso).</summary>
    public int ReleaseAll(string owner)
    {
        lock (_gate)
            return _leases.Values.Sum(l => l.RemoveAll(x => x.Owner == owner));
    }

    /// <summary>Chi tiene la risorsa adesso.</summary>
    public IReadOnlyList<Lease> Holders(string key, DateTimeOffset now)
    {
        lock (_gate)
            return [.. Live(key, now)];
    }

    /// <summary>Toglie i lease scaduti e li restituisce (chi li teneva ha smesso di rinnovarli: va avvisato).</summary>
    public IReadOnlyList<Lease> ExpireDue(DateTimeOffset now)
    {
        lock (_gate)
        {
            var expired = new List<Lease>();
            foreach (var list in _leases.Values)
                expired.AddRange(list.Where(l => l.ExpiresAt <= now));
            foreach (var list in _leases.Values)
                list.RemoveAll(l => l.ExpiresAt <= now);
            return expired;
        }
    }

    private List<Lease> Live(string key, DateTimeOffset now)
    {
        if (!_leases.TryGetValue(key, out var list))
            _leases[key] = list = [];
        list.RemoveAll(l => l.ExpiresAt <= now);
        return list;
    }
}
