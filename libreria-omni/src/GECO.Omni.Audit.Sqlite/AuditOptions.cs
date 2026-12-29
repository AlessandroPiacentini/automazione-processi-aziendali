namespace GECO.Omni.Audit;

/// <summary>Opzioni di <see cref="HashChainedAuditLog"/> (storage SQLite).</summary>
public sealed class AuditOptions
{
    /// <summary>Connection string SQLite (es. <c>"Data Source=audit.db"</c>, o <c>"Data Source=:memory:"</c> per un log in-memory).</summary>
    public string ConnectionString { get; set; } = "Data Source=audit.db";
}
