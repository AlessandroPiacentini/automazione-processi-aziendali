namespace GECO.Omni.Memory;

/// <summary>
/// Immutable, append-only audit log for memory operations.
/// All entries are persisted with a payload hash only — raw content is never stored.
/// </summary>
public interface IMemoryAuditLog
{
    /// <summary>Records a write (remember) operation.</summary>
    Task RecordWriteAsync(MemoryAuditEntry entry, CancellationToken ct = default);

    /// <summary>Records a read (recall) operation.</summary>
    Task RecordReadAsync(MemoryAuditEntry entry, CancellationToken ct = default);

    /// <summary>Records a delete (forget) operation.</summary>
    Task RecordDeleteAsync(MemoryAuditEntry entry, CancellationToken ct = default);
}
