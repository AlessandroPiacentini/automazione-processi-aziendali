using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GECO.Omni.Audit;
using GECO.Omni.Workforce.Domain;
using Microsoft.Data.Sqlite;

namespace GECO.Omni.Workforce.Audit;

/// <summary>
/// <see cref="IWorkforceAudit"/> su SQLite (doc 09): <b>una catena per tenant</b>, un file <c>&lt;radice&gt;/&lt;tenant&gt;/audit.db</c>.
/// La catena è quella di <c>GECO.Omni.Audit.Sqlite</c> (<see cref="HashChainedAuditLog"/>, hash identico fra backend): <c>Actor</c>,
/// <c>Action</c> (= tipo), <c>Target</c> (= <c>soggetto:id</c>) e <c>Outcome</c> vi stanno direttamente; il resto (trace, span, dati,
/// decision, token) è un documento JSON redatto nella tabella <c>audit_details</c> dello stesso file, e il suo SHA-256 è
/// <c>InputHash</c> dell'evento di catena. Alterare un dettaglio dopo la scrittura rompe quindi la verifica come alterare l'evento.
/// </summary>
public sealed class SqliteWorkforceAudit : IWorkforceAudit, IAuditQuery, IDisposable
{
    private readonly string _root;
    private readonly TimeProvider _time;
    private readonly object _gate = new();
    private readonly Dictionary<string, Partition> _partitions = new(StringComparer.Ordinal);
    private bool _disposed;

    /// <summary>Crea lo store; le partizioni (cartelle e file) nascono al primo evento di ogni tenant.</summary>
    /// <param name="rootDirectory">Cartella radice dell'audit del control plane.</param>
    /// <param name="time">Orologio dei timestamp (default: di sistema).</param>
    public SqliteWorkforceAudit(string rootDirectory, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        _root = Path.GetFullPath(rootDirectory);
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async ValueTask<string> AppendAsync(WorkforceAuditEvent auditEvent, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        Validate(auditEvent);
        var partition = GetPartition(auditEvent.Tenant)!; // create: true non restituisce mai null

        var detailJson = BuildDetail(auditEvent);
        var detailHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(detailJson)));
        var target = SecretRedactor.Redact($"{auditEvent.SubjectKind}:{auditEvent.SubjectId}");

        await partition.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var recorded = await partition.Chain.AppendAsync(
                new AuditEventDraft(auditEvent.Actor, auditEvent.Type, target, detailHash, auditEvent.Outcome), ct).ConfigureAwait(false);

            using var cmd = partition.Details.CreateCommand();
            cmd.CommandText = "INSERT INTO audit_details (event_id, trace_id, span_id, detail_json) VALUES ($e, $t, $s, $d);";
            cmd.Parameters.AddWithValue("$e", recorded.Id);
            cmd.Parameters.AddWithValue("$t", (object?)auditEvent.TraceId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$s", (object?)auditEvent.SpanId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$d", detailJson);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return recorded.Id;
        }
        finally
        {
            partition.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<AuditVerification> VerifyAsync(string tenant, CancellationToken ct = default)
    {
        var partition = GetPartition(tenant, create: false);
        if (partition is null)
            return new AuditVerification(true, 0, null);

        await partition.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var events = await partition.Chain.GetAllAsync(ct).ConfigureAwait(false);
            if (!await partition.Chain.VerifyIntegrityAsync(ct).ConfigureAwait(false))
                return new AuditVerification(false, events.Count, "La catena di hash non torna.");

            var details = await ReadDetailsAsync(partition, ct).ConfigureAwait(false);
            foreach (var e in events)
            {
                if (!details.TryGetValue(e.Id, out var json))
                    return new AuditVerification(false, events.Count, $"Dettaglio mancante per l'evento {e.Id}.");
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
                if (!string.Equals(hash, e.InputHash, StringComparison.Ordinal))
                    return new AuditVerification(false, events.Count, $"Il dettaglio dell'evento {e.Id} è stato alterato.");
            }
            return new AuditVerification(true, events.Count, null);
        }
        finally
        {
            partition.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<RecordedAuditEvent>> GetTraceAsync(string tenant, string traceId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(traceId);
        var partition = GetPartition(tenant, create: false);
        if (partition is null)
            return [];

        await partition.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var ids = new List<string>();
            using (var cmd = partition.Details.CreateCommand())
            {
                cmd.CommandText = "SELECT event_id FROM audit_details WHERE trace_id = $t ORDER BY rowid ASC;";
                cmd.Parameters.AddWithValue("$t", traceId);
                using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    ids.Add(reader.GetString(0));
            }
            return await LoadAsync(partition, tenant, ids, ct).ConfigureAwait(false);
        }
        finally
        {
            partition.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<RecordedAuditEvent>> GetRecentAsync(string tenant, int take, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(take);
        var partition = GetPartition(tenant, create: false);
        if (partition is null)
            return [];

        await partition.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var ids = new List<string>();
            using (var cmd = partition.Details.CreateCommand())
            {
                cmd.CommandText = "SELECT event_id FROM audit_details ORDER BY rowid DESC LIMIT $n;";
                cmd.Parameters.AddWithValue("$n", take);
                using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    ids.Add(reader.GetString(0));
            }
            return await LoadAsync(partition, tenant, ids, ct).ConfigureAwait(false);
        }
        finally
        {
            partition.Gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<RecordedAuditEvent>> GetRangeAsync(string tenant, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
        var partition = GetPartition(tenant, create: false);
        if (partition is null)
            return [];

        await partition.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var chain = await partition.Chain.GetAllAsync(ct).ConfigureAwait(false);
            var details = await ReadDetailsAsync(partition, ct).ConfigureAwait(false);
            var result = new List<RecordedAuditEvent>();
            foreach (var e in chain)
                if (e.Timestamp >= from && e.Timestamp < to && details.TryGetValue(e.Id, out var json))
                    result.Add(ToRecorded(tenant, e, json));
            return result;
        }
        finally
        {
            partition.Gate.Release();
        }
    }

    /// <summary>Chiude le connessioni.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            foreach (var p in _partitions.Values)
                p.Dispose();
            _partitions.Clear();
        }
    }

    private static void Validate(WorkforceAuditEvent e)
    {
        if (!Identifiers.IsValidTenantId(e.Tenant))
            throw new ArgumentException($"Tenant non valido: '{e.Tenant}'.", nameof(e));
        foreach (var (name, value) in new[] { ("Actor", e.Actor), ("Type", e.Type), ("SubjectKind", e.SubjectKind), ("SubjectId", e.SubjectId), ("Outcome", e.Outcome) })
        {
            if (string.IsNullOrWhiteSpace(value) || value.Contains('|', StringComparison.Ordinal))
                throw new ArgumentException($"{name} mancante o con un carattere non ammesso ('|' è il separatore della catena).", nameof(e));
        }
    }

    private static string BuildDetail(WorkforceAuditEvent e)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            if (e.TraceId is not null) w.WriteString("traceId", e.TraceId);
            if (e.SpanId is not null) w.WriteString("spanId", e.SpanId);
            if (e.Data is { } data)
            {
                w.WritePropertyName("data");
                SecretRedactor.Redact(data).WriteTo(w);
            }
            if (e.Decision is { } d)
            {
                w.WriteStartObject("decision");
                w.WriteString("motivazione", SecretRedactor.Redact(d.Rationale));
                w.WriteStartArray("alternative_scartate");
                foreach (var a in d.DiscardedAlternatives) w.WriteStringValue(SecretRedactor.Redact(a));
                w.WriteEndArray();
                w.WriteStartArray("input_refs");
                foreach (var r in d.InputRefs) w.WriteStringValue(r);
                w.WriteEndArray();
                if (d.Confidence is { } c) w.WriteNumber("confidenza", c);
                w.WriteEndObject();
            }
            if (e.Usage is { } u)
            {
                w.WriteStartObject("usage");
                w.WriteNumber("input_tokens", u.InputTokens);
                w.WriteNumber("output_tokens", u.OutputTokens);
                w.WriteNumber("cache_read_tokens", u.CacheReadTokens);
                w.WriteNumber("cache_creation_tokens", u.CacheCreationTokens);
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private async Task<IReadOnlyList<RecordedAuditEvent>> LoadAsync(Partition partition, string tenant, List<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
            return [];
        var chain = (await partition.Chain.GetAllAsync(ct).ConfigureAwait(false)).ToDictionary(e => e.Id, StringComparer.Ordinal);
        var details = await ReadDetailsAsync(partition, ct).ConfigureAwait(false);
        var result = new List<RecordedAuditEvent>(ids.Count);
        foreach (var id in ids)
        {
            if (!chain.TryGetValue(id, out var e) || !details.TryGetValue(id, out var json))
                continue;
            result.Add(ToRecorded(tenant, e, json));
        }
        return result;
    }

    private static RecordedAuditEvent ToRecorded(string tenant, AuditEvent e, string detailJson)
    {
        using var doc = JsonDocument.Parse(detailJson);
        var root = doc.RootElement;
        var colon = e.Target.IndexOf(':', StringComparison.Ordinal);
        var kind = colon > 0 ? e.Target[..colon] : e.Target;
        var id = colon > 0 ? e.Target[(colon + 1)..] : string.Empty;

        DecisionRecord? decision = null;
        if (root.TryGetProperty("decision", out var d))
        {
            decision = new DecisionRecord(
                d.GetProperty("motivazione").GetString() ?? string.Empty,
                d.GetProperty("alternative_scartate").EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToList(),
                d.GetProperty("input_refs").EnumerateArray().Select(x => x.GetString() ?? string.Empty).ToList(),
                d.TryGetProperty("confidenza", out var c) ? c.GetDouble() : null);
        }
        TokenUsage? usage = null;
        if (root.TryGetProperty("usage", out var u))
        {
            usage = new TokenUsage(u.GetProperty("input_tokens").GetInt64(), u.GetProperty("output_tokens").GetInt64(),
                u.GetProperty("cache_read_tokens").GetInt64(), u.GetProperty("cache_creation_tokens").GetInt64());
        }

        var ev = new WorkforceAuditEvent(
            tenant, e.Actor, e.Action, kind, id,
            root.TryGetProperty("traceId", out var t) ? t.GetString() : null,
            root.TryGetProperty("spanId", out var s) ? s.GetString() : null,
            root.TryGetProperty("data", out var data) ? data.Clone() : null,
            decision, usage, e.Outcome);
        return new RecordedAuditEvent(e.Id, new DateTimeOffset(DateTime.SpecifyKind(e.Timestamp, DateTimeKind.Utc)), ev);
    }

    private static async Task<Dictionary<string, string>> ReadDetailsAsync(Partition partition, CancellationToken ct)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        using var cmd = partition.Details.CreateCommand();
        cmd.CommandText = "SELECT event_id, detail_json FROM audit_details;";
        using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
            map[reader.GetString(0)] = reader.GetString(1);
        return map;
    }

    private Partition? GetPartition(string tenant, bool create = true)
    {
        if (!Identifiers.IsValidTenantId(tenant))
            throw new ArgumentException($"Tenant non valido: '{tenant}'.", nameof(tenant));

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_partitions.TryGetValue(tenant, out var existing))
                return existing;

            var directory = Path.Combine(_root, tenant);
            var file = Path.Combine(directory, "audit.db");
            if (!create && !File.Exists(file))
                return null;

            Directory.CreateDirectory(directory);
            var partition = new Partition(file, _time);
            _partitions[tenant] = partition;
            return partition;
        }
    }

    private sealed class Partition : IDisposable
    {
        public Partition(string file, TimeProvider time)
        {
            var connectionString = new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString();
            Chain = new HashChainedAuditLog(new AuditOptions { ConnectionString = connectionString }, time);
            Details = new SqliteConnection(connectionString);
            Details.Open();
            using var cmd = Details.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS audit_details (
                    event_id TEXT PRIMARY KEY,
                    trace_id TEXT NULL,
                    span_id TEXT NULL,
                    detail_json TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_audit_details_trace ON audit_details (trace_id);
                """;
            cmd.ExecuteNonQuery();
        }

        public HashChainedAuditLog Chain { get; }

        public SqliteConnection Details { get; }

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public void Dispose()
        {
            Details.Dispose();
            Chain.Dispose();
            Gate.Dispose();
        }
    }
}
