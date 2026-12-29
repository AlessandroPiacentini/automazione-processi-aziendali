namespace GECO.Omni.Judge;

/// <summary>Persistenza dei casi (fascicoli con evidenze accumulate). Backend in Judge.Storage.*.</summary>
public interface ICaseFileStore
{
    /// <summary>Crea un nuovo caso per il soggetto e la rubrica indicati. Restituisce il <see cref="CaseFile.CaseId"/> generato.</summary>
    Task<string> CreateAsync(string tenantId, JudgmentSubject subject, string rubricId, CancellationToken ct = default);

    /// <summary>Accoda evidenze a un caso aperto.</summary>
    Task AppendEvidenceAsync(string tenantId, string caseId, IReadOnlyList<Evidence> evidence, CancellationToken ct = default);

    /// <summary>Recupera un caso per id. Restituisce null se non esiste (o non appartiene al tenant).</summary>
    Task<CaseFile?> GetAsync(string tenantId, string caseId, CancellationToken ct = default);

    /// <summary>Chiude definitivamente un caso.</summary>
    Task CloseAsync(string tenantId, string caseId, CancellationToken ct = default);
}
