using System.Security.Cryptography;
using System.Text;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Normalization;

namespace GECO.CRM.Domain.Entities;

/// <summary>
/// Area di staging prima di diventare un'`Azienda` vera: il sourcing produce spazzatura
/// in quantità, questo evita che entri direttamente nel dato pulito. <see cref="DedupKey"/> con indice
/// univoco garantisce l'idempotenza per costruzione (rieseguire lo stesso sourcing non crea duplicati),
/// non per disciplina di chi chiama.
/// </summary>
public class SourceCandidate
{
    public Guid Id { get; private set; }
    public Guid VerticalId { get; private set; }
    public string RawName { get; private set; } = string.Empty;
    public string? PartitaIva { get; private set; }
    public string? EmailDomain { get; private set; }
    public string RawJson { get; private set; } = string.Empty;
    public string SourceName { get; private set; } = string.Empty;
    public string? SourceUrl { get; private set; }
    public string DedupKey { get; private set; } = string.Empty;
    public CandidateStatus Status { get; private set; } = CandidateStatus.Nuovo;
    public Guid? PromotedToAziendaId { get; private set; }
    /// <summary>Richiesto da outreach_discard_candidate(reason), stesso pattern di Azienda.DiscardReason.</summary>
    public string? DiscardReason { get; private set; }
    public DateTime CreatedAt { get; private set; }

    private SourceCandidate()
    {
    }

    public static SourceCandidate Create(
        Guid verticalId, string rawName, string? partitaIva, string? emailDomain, string rawJson, string sourceName, string? sourceUrl = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawName);
        ArgumentException.ThrowIfNullOrWhiteSpace(rawJson);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceName);

        var nameNormalized = CompanyNameNormalizer.Normalize(rawName);

        return new SourceCandidate
        {
            Id = Guid.NewGuid(),
            VerticalId = verticalId,
            RawName = rawName,
            PartitaIva = partitaIva,
            EmailDomain = emailDomain,
            RawJson = rawJson,
            SourceName = sourceName,
            SourceUrl = sourceUrl,
            DedupKey = ComputeDedupKey(nameNormalized, partitaIva, emailDomain),
            Status = CandidateStatus.Nuovo,
            CreatedAt = DateTime.UtcNow
        };
    }

    /// <summary>SHA256(nameNormalized|PartitaIva|EmailDomain) — stessa convenzione hex-lowercase di DecisionHasher.</summary>
    public static string ComputeDedupKey(string nameNormalized, string? partitaIva, string? emailDomain)
    {
        var payload = string.Join('|', nameNormalized, partitaIva ?? string.Empty, emailDomain ?? string.Empty);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexStringLower(bytes);
    }

    public void MarkPromoted(Guid aziendaId)
    {
        EnsureNuovo();
        Status = CandidateStatus.Promosso;
        PromotedToAziendaId = aziendaId;
    }

    /// <summary>Un'azienda con lo stesso NameNormalized esiste già nel verticale — punta a quella, non ne crea una seconda.</summary>
    public void MarkDuplicate(Guid existingAziendaId)
    {
        EnsureNuovo();
        Status = CandidateStatus.Duplicato;
        PromotedToAziendaId = existingAziendaId;
    }

    public void Discard(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        EnsureNuovo();
        Status = CandidateStatus.Scartato;
        DiscardReason = reason;
    }

    private void EnsureNuovo()
    {
        if (Status != CandidateStatus.Nuovo)
        {
            throw new InvalidOperationException($"Il candidato è già {Status}: non può cambiare stato di nuovo.");
        }
    }
}
