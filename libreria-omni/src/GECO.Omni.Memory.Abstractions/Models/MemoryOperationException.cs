namespace GECO.Omni.Memory;

/// <summary>
/// Base exception for all memory subsystem errors. All throwable exceptions extend this class.
/// </summary>
public class MemoryOperationException : Exception
{
    /// <summary>Initialises a new instance with a message.</summary>
    public MemoryOperationException(string message) : base(message) { }

    /// <summary>Initialises a new instance with a message and inner exception.</summary>
    public MemoryOperationException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// Thrown when a <see cref="MemoryItem"/> is referenced by id but cannot be found.
/// </summary>
public sealed class MemoryNotFoundException : MemoryOperationException
{
    /// <summary>Id of the item that was not found.</summary>
    public string ItemId { get; }

    /// <summary>Tenant in which the lookup was performed.</summary>
    public string TenantId { get; }

    /// <summary>Initialises a new instance for the given <paramref name="itemId"/>.</summary>
    public MemoryNotFoundException(string tenantId, string itemId)
        : base($"Memory item '{itemId}' not found for tenant '{tenantId}'.")
    {
        TenantId = tenantId;
        ItemId = itemId;
    }
}

/// <summary>
/// Thrown when a quota limit has been exceeded and the policy enforces a hard block.
/// In V1 the default policy is soft (warning only); this exception is reserved for V2 hard-quota.
/// </summary>
public sealed class MemoryQuotaExceededException : MemoryOperationException
{
    /// <summary>The tenant that exceeded the quota.</summary>
    public string TenantId { get; }

    /// <summary>The operation type that triggered the quota check.</summary>
    public string OperationType { get; }

    /// <summary>Initialises a new instance with quota details.</summary>
    public MemoryQuotaExceededException(string tenantId, string operationType, double current, double limit)
        : base($"Quota exceeded for tenant '{tenantId}', operation '{operationType}': {current} > {limit}.")
    {
        TenantId = tenantId;
        OperationType = operationType;
    }
}

/// <summary>
/// Thrown when the embedding pipeline fails to produce a vector for the given content.
/// </summary>
public sealed class MemoryEmbeddingException : MemoryOperationException
{
    /// <summary>Initialises a new instance with a message.</summary>
    public MemoryEmbeddingException(string message) : base(message) { }

    /// <summary>Initialises a new instance with a message and inner exception.</summary>
    public MemoryEmbeddingException(string message, Exception inner) : base(message, inner) { }
}
