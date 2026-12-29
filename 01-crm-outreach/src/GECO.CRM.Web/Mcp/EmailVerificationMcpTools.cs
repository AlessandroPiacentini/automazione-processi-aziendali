using System.ComponentModel;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Domain.Verification;
using GECO.CRM.Infrastructure.EmailPatterns;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

/// <summary>
/// Superficie di comando della verifica email — l'unico posto dove una verifica email reale (rete) è invocata: il
/// contatto viene sempre verificato per azione esplicita, mai come effetto collaterale automatico di
/// un altro tool.
/// </summary>
[McpServerToolType]
public static class EmailVerificationMcpTools
{
    [McpServerTool(Name = "outreach_verify_email"), Description(
        "Verifica l'email di un contatto (cascata sintassi+MX, opzionalmente provider esterno) e aggiorna EmailStatus di conseguenza.")]
    public static async Task<McpEmailVerificationResultDto> VerifyEmail(
        IContactRepository contactRepository,
        IEmailVerifier verifier,
        IUnitOfWork unitOfWork,
        string contactId,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(contactId);
        var contact = await contactRepository.GetByIdAsync(id, includeActivities: false, cancellationToken)
            ?? throw new McpException($"Contatto {contactId} non trovato.");

        if (string.IsNullOrWhiteSpace(contact.Email))
        {
            throw new McpException("Il contatto non ha un'email da verificare.");
        }

        var result = await verifier.VerifyAsync(contact.Email, cancellationToken);
        contact.SetEmailStatus(EmailVerificationStatusMapper.ToEmailStatus(result.Status, contact.EmailStatus));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return ToDto(contact.Id, result, contact.EmailStatus);
    }

    [McpServerTool(Name = "outreach_bulk_verify"), Description(
        "Verifica in blocco i contatti con email Probabile (opzionalmente filtrati per verticale), fino a limit — mai più.")]
    public static async Task<McpBulkVerifyResultDto> BulkVerify(
        IContactRepository contactRepository,
        IVerticalRepository verticalRepository,
        IEmailVerifier verifier,
        IUnitOfWork unitOfWork,
        [Description("Chiave del verticale; omessa = tutti i verticali.")] string? verticalKey = null,
        [Description("Massimo numero di contatti verificati in questa chiamata (default 50).")] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        Guid? verticalId = null;
        if (!string.IsNullOrWhiteSpace(verticalKey))
        {
            var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
                ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");
            verticalId = vertical.Id;
        }

        var clampedLimit = Math.Clamp(limit, 1, 200);
        var candidates = await contactRepository.SearchAsync(
            new ContactSearchQuery(EmailStatus: EmailStatus.Probabile, VerticalId: verticalId, PageSize: clampedLimit),
            cancellationToken);

        var results = new List<McpEmailVerificationResultDto>();
        foreach (var contact in candidates.Items)
        {
            if (string.IsNullOrWhiteSpace(contact.Email))
            {
                continue;
            }

            var result = await verifier.VerifyAsync(contact.Email, cancellationToken);
            contact.SetEmailStatus(EmailVerificationStatusMapper.ToEmailStatus(result.Status, contact.EmailStatus));
            results.Add(ToDto(contact.Id, result, contact.EmailStatus));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new McpBulkVerifyResultDto(results.Count, results);
    }

    [McpServerTool(Name = "outreach_get_domain_pattern"), Description("Pattern email appreso per un dominio — null se mai calcolato.")]
    public static async Task<McpDomainEmailPatternDto?> GetDomainPattern(
        IDomainEmailPatternRepository patternRepository,
        string domain,
        CancellationToken cancellationToken = default)
    {
        var pattern = await patternRepository.GetByDomainAsync(domain, cancellationToken);
        return pattern is null ? null : ToDto(pattern);
    }

    [McpServerTool(Name = "outreach_deduce_email"), Description(
        "Ipotesi di email dal pattern noto del dominio, con la confidenza — non scrive nulla, non è una verifica.")]
    public static async Task<McpEmailDeductionDto> DeduceEmail(
        EmailDeducer deducer,
        IDomainEmailPatternRepository patternRepository,
        string fullName,
        string domain,
        CancellationToken cancellationToken = default)
    {
        var (email, status) = await deducer.DeduceAsync(fullName, domain, cancellationToken);
        var pattern = await patternRepository.GetByDomainAsync(domain, cancellationToken);
        return new McpEmailDeductionDto(email, status.ToString(), pattern?.Pattern.ToString(), pattern?.Confidence ?? 0.0);
    }

    private static McpEmailVerificationResultDto ToDto(Guid contactId, EmailVerificationResult result, EmailStatus newEmailStatus) => new(
        contactId, result.Status.ToString(), result.Detail, result.Provider, result.CheckedAt, newEmailStatus.ToString());

    private static McpDomainEmailPatternDto ToDto(DomainEmailPattern p) => new(
        p.Domain, p.Pattern.ToString(), p.ConfirmedSamples, p.Confidence, p.LastUpdatedAt);

    private static Guid ParseGuidOrThrow(string contactId) =>
        Guid.TryParse(contactId, out var id) ? id : throw new McpException($"contactId '{contactId}' non è un Guid valido.");
}
