using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using Microsoft.Data.Sqlite;

namespace GECO.Omni.Workforce.Storage.Sqlite;

/// <summary>
/// <see cref="IAgentBus"/> su SQLite con outbox persistente (doc 07 §6, NFR-011): ogni messaggio accettato è su disco prima che
/// <see cref="PublishAsync"/> torni, quindi un riavvio non ne perde. Consegna <b>at-least-once</b>: un messaggio preso con
/// <see cref="LeaseAsync"/> e non confermato rientra in coda alla scadenza del lease; dopo <see cref="MaxAttempts"/> tentativi va
/// in dead letter. L'idempotenza è sull'id del messaggio. Le regole (<see cref="IMessagePolicy"/>) si applicano prima di accodare e
/// ogni passaggio è in audit.
/// </summary>
public sealed class SqliteAgentBus : SqliteStore, IAgentBus
{
    private const int MaxLoggedPayloadChars = 4096;

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS messages (
            seq INTEGER PRIMARY KEY AUTOINCREMENT,
            id TEXT NOT NULL UNIQUE,
            trace_id TEXT NOT NULL,
            tenant TEXT NOT NULL,
            correlation_id TEXT NULL,
            to_kind INTEGER NOT NULL,
            to_id TEXT NULL,
            type INTEGER NOT NULL,
            priority INTEGER NOT NULL,
            status TEXT NOT NULL,
            attempts INTEGER NOT NULL DEFAULT 0,
            lease_until TEXT NULL,
            not_before TEXT NULL,
            last_error TEXT NULL,
            expires_at TEXT NULL,
            is_open INTEGER NOT NULL DEFAULT 0,
            taken INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            json TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_messages_lane ON messages (to_kind, status, priority DESC, seq);
        CREATE INDEX IF NOT EXISTS ix_messages_trace ON messages (trace_id, seq);
        CREATE INDEX IF NOT EXISTS ix_messages_corr ON messages (correlation_id, is_open);
        CREATE INDEX IF NOT EXISTS ix_messages_expiry ON messages (is_open, expires_at);
        """;

    private readonly IMessagePolicy _policy;
    private readonly IWorkforceAudit _audit;
    private readonly TimeProvider _time;

    /// <summary>Apre il bus sul file dato.</summary>
    /// <param name="databaseFile">File SQLite del bus.</param>
    /// <param name="policy">Regole applicate a ogni messaggio.</param>
    /// <param name="audit">Audit di sistema.</param>
    /// <param name="time">Orologio (default: di sistema).</param>
    /// <param name="maxAttempts">Tentativi di consegna prima della dead letter (default 5).</param>
    public SqliteAgentBus(string databaseFile, IMessagePolicy policy, IWorkforceAudit audit, TimeProvider? time = null, int maxAttempts = 5)
        : base(databaseFile, Schema)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _time = time ?? TimeProvider.System;
        MaxAttempts = maxAttempts;
    }

    /// <summary>Tentativi di consegna prima della dead letter.</summary>
    public int MaxAttempts { get; }

    /// <inheritdoc />
    public async ValueTask<PublishResult> PublishAsync(BusMessage message, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var verdict = _policy.Evaluate(message);
        if (!verdict.Allowed)
        {
            await AuditMessageAsync(message, AuditEventTypes.MessageRejected, "rejected", verdict.Reason, ct).ConfigureAwait(false);
            return PublishResult.Rejected(verdict.Reason ?? "Messaggio non ammesso.");
        }

        var json = BusMessageJson.Serialize(message);
        var outcome = await InTransactionAsync((c, tx) => Insert(c, tx, message, json), ct).ConfigureAwait(false);
        if (outcome == InsertOutcome.Duplicate)
            return PublishResult.Ok;
        if (outcome == InsertOutcome.NoOpenRequest)
        {
            const string reason = "Nessuna richiesta aperta a cui rispondere (già chiusa, scaduta o inesistente).";
            await AuditMessageAsync(message, AuditEventTypes.MessageRejected, "rejected", reason, ct).ConfigureAwait(false);
            return PublishResult.Rejected(reason);
        }

        try
        {
            await AuditMessageAsync(message, AuditEventTypes.MessageSent, "queued", null, ct).ConfigureAwait(false);
        }
        catch
        {
            // Chi non riesce ad auditare non procede: il messaggio non resta in coda senza traccia.
            await WithConnectionAsync(c => { using var d = Command(c, null, "DELETE FROM messages WHERE id = $id;", ("$id", message.Id)); return d.ExecuteNonQuery(); }, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        return PublishResult.Ok;
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<BusMessage>> LeaseAsync(AddressKind lane, int max, TimeSpan lease, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(max, 1);
        if (lease <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(lease));

        var now = _time.GetUtcNow();
        var (leased, dead) = await InTransactionAsync((c, tx) =>
        {
            var picked = new List<BusMessage>();
            var killed = new List<BusMessage>();
            var rows = new List<(long Seq, int Attempts, string Json)>();
            using (var select = Command(c, tx, """
                SELECT seq, attempts, json FROM messages
                WHERE to_kind = $lane AND ((status = 'Queued' AND (not_before IS NULL OR not_before <= $now)) OR (status = 'Leased' AND lease_until <= $now))
                ORDER BY priority DESC, seq LIMIT $max;
                """, ("$lane", (int)lane), ("$now", Stamp(now)), ("$max", max)))
            using (var r = select.ExecuteReader())
            {
                while (r.Read())
                    rows.Add((r.GetInt64(0), r.GetInt32(1), r.GetString(2)));
            }

            foreach (var (seq, attempts, json) in rows)
            {
                if (attempts >= MaxAttempts)
                {
                    using var kill = Command(c, tx, "UPDATE messages SET status = 'Dead', lease_until = NULL, last_error = COALESCE(last_error, 'lease scaduto senza conferma') WHERE seq = $s;", ("$s", seq));
                    kill.ExecuteNonQuery();
                    killed.Add(BusMessageJson.Deserialize(json));
                    continue;
                }
                using var mark = Command(c, tx, "UPDATE messages SET status = 'Leased', attempts = attempts + 1, lease_until = $u WHERE seq = $s;", ("$u", Stamp(now + lease)), ("$s", seq));
                mark.ExecuteNonQuery();
                picked.Add(BusMessageJson.Deserialize(json));
            }
            return (picked, killed);
        }, ct).ConfigureAwait(false);

        foreach (var m in dead)
            await AuditMessageAsync(m, AuditEventTypes.MessageDeadLettered, "dead", "lease scaduto senza conferma", ct).ConfigureAwait(false);
        return leased;
    }

    /// <inheritdoc />
    public async ValueTask AckAsync(string messageId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        var message = await InTransactionAsync((c, tx) =>
        {
            using var update = Command(c, tx, "UPDATE messages SET status = 'Delivered', lease_until = NULL WHERE id = $id AND status = 'Leased';", ("$id", messageId));
            return update.ExecuteNonQuery() == 1 ? Load(c, tx, messageId) : null;
        }, ct).ConfigureAwait(false);

        if (message is not null)
            await AuditMessageAsync(message, AuditEventTypes.MessageDelivered, "delivered", null, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<DeliveryFailure> NackAsync(string messageId, string error, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        var (attempts, dead, message) = await InTransactionAsync((c, tx) =>
        {
            int attempts;
            using (var read = Command(c, tx, "SELECT attempts FROM messages WHERE id = $id AND status = 'Leased';", ("$id", messageId)))
            {
                var value = read.ExecuteScalar();
                if (value is null)
                    return (0, false, (BusMessage?)null);
                attempts = Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture);
            }

            var isDead = attempts >= MaxAttempts;
            using var update = Command(c, tx, "UPDATE messages SET status = $s, lease_until = NULL, last_error = $e WHERE id = $id;",
                ("$s", isDead ? "Dead" : "Queued"), ("$e", Truncate(error, 500)), ("$id", messageId));
            update.ExecuteNonQuery();
            return (attempts, isDead, isDead ? Load(c, tx, messageId) : null);
        }, ct).ConfigureAwait(false);

        if (dead && message is not null)
            await AuditMessageAsync(message, AuditEventTypes.MessageDeadLettered, "dead", error, ct).ConfigureAwait(false);
        return new DeliveryFailure(dead, attempts);
    }

    /// <inheritdoc />
    public async ValueTask DeferAsync(string messageId, DateTimeOffset notBefore, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);
        await WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "UPDATE messages SET status = 'Queued', lease_until = NULL, not_before = $nb, attempts = MAX(attempts - 1, 0) WHERE id = $id AND status = 'Leased';",
                ("$nb", Stamp(notBefore)), ("$id", messageId));
            return cmd.ExecuteNonQuery();
        }, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<bool> HasUnreadRepliesAsync(AgentIdentity agent, string thread, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, """
                SELECT 1 FROM messages r
                WHERE tenant = $t AND to_kind = $k AND to_id = $a AND type IN ($answer, $result, $event) AND taken = 0
                  AND EXISTS (SELECT 1 FROM messages q
                              WHERE q.correlation_id = r.correlation_id AND q.type IN ($ask, $approval) AND json_extract(q.json, '$.payload.thread') = $thread)
                LIMIT 1;
                """, ("$t", agent.TenantId), ("$k", (int)AddressKind.Agent), ("$a", agent.AgentId), ("$thread", thread),
                ("$answer", (int)MessageType.Answer), ("$result", (int)MessageType.ApprovalResult), ("$event", (int)MessageType.Event),
                ("$ask", (int)MessageType.Ask), ("$approval", (int)MessageType.ApprovalRequest));
            return cmd.ExecuteScalar() is not null;
        }, ct);
    }

    /// <inheritdoc />
    public ValueTask<bool> WasReadAsync(string messageId, CancellationToken ct = default) =>
        WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "SELECT taken FROM messages WHERE id = $id;", ("$id", messageId));
            return cmd.ExecuteScalar() is long taken && taken == 1;
        }, ct);

    /// <inheritdoc />
    public ValueTask<BusMessage?> FindRequestAsync(string correlationId, CancellationToken ct = default) =>
        WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "SELECT json FROM messages WHERE correlation_id = $c AND type IN ($ask, $approval) ORDER BY seq DESC LIMIT 1;",
                ("$c", correlationId), ("$ask", (int)MessageType.Ask), ("$approval", (int)MessageType.ApprovalRequest));
            return cmd.ExecuteScalar() is string json ? BusMessageJson.Deserialize(json) : null;
        }, ct);

    /// <inheritdoc />
    public ValueTask<BusMessage?> GetAsync(string messageId, CancellationToken ct = default) =>
        WithConnectionAsync(c => Load(c, null, messageId), ct);

    /// <inheritdoc />
    public ValueTask<BusMessage?> FindOpenRequestAsync(string correlationId, CancellationToken ct = default) =>
        WithConnectionAsync(c =>
        {
            using var cmd = Command(c, null, "SELECT json FROM messages WHERE correlation_id = $c AND is_open = 1 ORDER BY seq DESC LIMIT 1;", ("$c", correlationId));
            return cmd.ExecuteScalar() is string json ? BusMessageJson.Deserialize(json) : null;
        }, ct);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<BusMessage>> ListOpenRequestsAsync(string? tenant, CancellationToken ct = default) =>
        WithConnectionAsync<IReadOnlyList<BusMessage>>(c =>
        {
            using var cmd = tenant is null
                ? Command(c, null, "SELECT json FROM messages WHERE is_open = 1 ORDER BY seq;")
                : Command(c, null, "SELECT json FROM messages WHERE is_open = 1 AND tenant = $t ORDER BY seq;", ("$t", tenant));
            return ReadAll(cmd);
        }, ct);

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<BusMessage>> TakeRepliesAsync(AgentIdentity agent, string? thread = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(agent);
        return InTransactionAsync<IReadOnlyList<BusMessage>>((c, tx) =>
        {
            using var select = Command(c, tx, """
                SELECT seq, json FROM messages r
                WHERE tenant = $t AND to_kind = $k AND to_id = $a AND type IN ($answer, $result, $event) AND taken = 0
                  AND ($thread IS NULL OR EXISTS (
                        SELECT 1 FROM messages q
                        WHERE q.correlation_id = r.correlation_id AND q.type IN ($ask, $approval) AND json_extract(q.json, '$.payload.thread') = $thread))
                ORDER BY seq;
                """, ("$thread", thread), ("$ask", (int)MessageType.Ask), ("$approval", (int)MessageType.ApprovalRequest), ("$t", agent.TenantId), ("$k", (int)AddressKind.Agent), ("$a", agent.AgentId),
                ("$answer", (int)MessageType.Answer), ("$result", (int)MessageType.ApprovalResult), ("$event", (int)MessageType.Event));
            var seqs = new List<long>();
            var messages = new List<BusMessage>();
            using (var r = select.ExecuteReader())
            {
                while (r.Read())
                {
                    seqs.Add(r.GetInt64(0));
                    messages.Add(BusMessageJson.Deserialize(r.GetString(1)));
                }
            }
            foreach (var seq in seqs)
            {
                using var mark = Command(c, tx, "UPDATE messages SET taken = 1 WHERE seq = $s;", ("$s", seq));
                mark.ExecuteNonQuery();
            }
            return messages;
        }, ct);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<BusMessage>> CloseExpiredAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var expired = await InTransactionAsync<IReadOnlyList<BusMessage>>((c, tx) =>
        {
            using var select = Command(c, tx, "SELECT seq, json FROM messages WHERE is_open = 1 AND expires_at IS NOT NULL AND expires_at <= $now ORDER BY seq;", ("$now", Stamp(now)));
            var seqs = new List<long>();
            var messages = new List<BusMessage>();
            using (var r = select.ExecuteReader())
            {
                while (r.Read())
                {
                    seqs.Add(r.GetInt64(0));
                    messages.Add(BusMessageJson.Deserialize(r.GetString(1)));
                }
            }
            foreach (var seq in seqs)
            {
                using var close = Command(c, tx, "UPDATE messages SET is_open = 0 WHERE seq = $s AND is_open = 1;", ("$s", seq));
                close.ExecuteNonQuery();
            }
            return messages;
        }, ct).ConfigureAwait(false);

        foreach (var m in expired)
        {
            var type = m.Type == MessageType.ApprovalRequest ? AuditEventTypes.ApprovalExpired : AuditEventTypes.AskExpired;
            await AuditMessageAsync(m, type, "expired", m.OnExpire?.ToString(), ct).ConfigureAwait(false);
        }
        return expired;
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<BusMessage>> GetTraceAsync(string traceId, CancellationToken ct = default) =>
        WithConnectionAsync<IReadOnlyList<BusMessage>>(c =>
        {
            using var cmd = Command(c, null, "SELECT json FROM messages WHERE trace_id = $t ORDER BY seq;", ("$t", traceId));
            return ReadAll(cmd);
        }, ct);

    private enum InsertOutcome { Inserted, Duplicate, NoOpenRequest }

    private static InsertOutcome Insert(SqliteConnection c, SqliteTransaction tx, BusMessage m, string json)
    {
        // Una risposta chiude la richiesta aperta del suo thread, o non c'è: la seconda risposta a un pulsante non fa nulla.
        if (m.Type is MessageType.Answer or MessageType.ApprovalResult)
        {
            using var exists = Command(c, tx, "SELECT 1 FROM messages WHERE id = $id;", ("$id", m.Id));
            if (exists.ExecuteScalar() is not null)
                return InsertOutcome.Duplicate;

            using var close = Command(c, tx, "UPDATE messages SET is_open = 0 WHERE correlation_id = $c AND tenant = $t AND is_open = 1;", ("$c", m.CorrelationId), ("$t", m.Tenant));
            if (close.ExecuteNonQuery() == 0)
                return InsertOutcome.NoOpenRequest;
        }

        var isOpen = m.Type is MessageType.Ask or MessageType.ApprovalRequest;
        using var cmd = Command(c, tx, """
            INSERT OR IGNORE INTO messages (id, trace_id, tenant, correlation_id, to_kind, to_id, type, priority, status, expires_at, is_open, created_at, json)
            VALUES ($id, $trace, $tenant, $corr, $tk, $ti, $type, $prio, 'Queued', $exp, $open, $created, $json);
            """,
            ("$id", m.Id), ("$trace", m.TraceId), ("$tenant", m.Tenant), ("$corr", m.CorrelationId), ("$tk", (int)m.To.Kind), ("$ti", m.To.Id),
            ("$type", (int)m.Type), ("$prio", (int)m.Priority), ("$exp", m.ExpiresAt is { } e ? Stamp(e) : null), ("$open", isOpen ? 1 : 0),
            ("$created", Stamp(m.CreatedAt)), ("$json", json));
        return cmd.ExecuteNonQuery() == 1 ? InsertOutcome.Inserted : InsertOutcome.Duplicate;
    }

    private static BusMessage? Load(SqliteConnection c, SqliteTransaction? tx, string id)
    {
        using var cmd = Command(c, tx, "SELECT json FROM messages WHERE id = $id;", ("$id", id));
        return cmd.ExecuteScalar() is string json ? BusMessageJson.Deserialize(json) : null;
    }

    private static List<BusMessage> ReadAll(SqliteCommand cmd)
    {
        var list = new List<BusMessage>();
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(BusMessageJson.Deserialize(r.GetString(0)));
        return list;
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max];

    private async ValueTask AuditMessageAsync(BusMessage m, string type, string outcome, string? reason, CancellationToken ct)
    {
        var raw = m.Payload.ValueKind == JsonValueKind.Undefined ? "null" : m.Payload.GetRawText();
        using var data = JsonDocument.Parse(BuildData(m, reason, raw));
        await _audit.AppendAsync(new WorkforceAuditEvent(
            m.Tenant, m.From.Kind == AddressKind.User ? "ceo" : m.From.ToString(), type, "message", m.Id,
            m.TraceId, m.SpanId, data.RootElement.Clone(), m.Decision, Outcome: outcome), ct).ConfigureAwait(false);
    }

    private static string BuildData(BusMessage m, string? reason, string rawPayload)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("type", m.Type.ToString());
            w.WriteString("to", m.To.ToString());
            w.WriteString("priority", m.Priority.ToString());
            w.WriteString("trust", m.Trust.ToString());
            if (m.CorrelationId is not null) w.WriteString("correlationId", m.CorrelationId);
            if (m.ParentSpanId is not null) w.WriteString("parentSpanId", m.ParentSpanId);
            if (m.ExpiresAt is { } e) w.WriteString("expiresAt", e);
            if (reason is not null) w.WriteString("reason", reason);
            if (rawPayload.Length <= MaxLoggedPayloadChars)
            {
                w.WritePropertyName("payload");
                using var doc = JsonDocument.Parse(rawPayload);
                doc.RootElement.WriteTo(w);
            }
            else
            {
                w.WriteNumber("payloadLength", rawPayload.Length);
            }
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }
}
