using System.ComponentModel;
using System.Text.Json;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Normalization;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Sourcing;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace GECO.CRM.Web.Mcp;

/// <summary>La superficie di comando del sourcing (staging prima di diventare Azienda).</summary>
[McpServerToolType]
public static class SourceCandidateMcpTools
{
    [McpServerTool(Name = "outreach_add_candidates"), Description(
        "Aggiunge candidati in blocco da un array JSON [{rawName, partitaIva?, emailDomain?, sourceName, sourceUrl?}, ...]. " +
        "Idempotente: un candidato con lo stesso DedupKey (nome normalizzato+partitaIva+emailDomain), già presente o ripetuto nello stesso batch, viene contato come duplicato, mai creato due volte.")]
    public static async Task<McpAddCandidatesResultDto> AddCandidates(
        ISourceCandidateRepository candidateRepository,
        IVerticalRepository verticalRepository,
        IUnitOfWork unitOfWork,
        string verticalKey,
        string candidatesJson,
        CancellationToken cancellationToken = default)
    {
        var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
            ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");

        using var doc = ParseCandidatesJsonOrThrow(candidatesJson);

        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new McpException("candidatesJson deve essere un array JSON.");
        }

        var seenInBatch = new HashSet<string>();
        var created = 0;
        var duplicates = 0;

        foreach (var element in doc.RootElement.EnumerateArray())
        {
            var rawName = element.TryGetProperty("rawName", out var rn) ? rn.GetString() : null;
            if (string.IsNullOrWhiteSpace(rawName))
            {
                throw new McpException("Ogni candidato deve avere rawName.");
            }
            var sourceName = element.TryGetProperty("sourceName", out var sn) ? sn.GetString() : null;
            if (string.IsNullOrWhiteSpace(sourceName))
            {
                throw new McpException($"sourceName obbligatorio per il candidato '{rawName}'.");
            }
            var partitaIva = element.TryGetProperty("partitaIva", out var pi) ? pi.GetString() : null;
            var emailDomain = element.TryGetProperty("emailDomain", out var ed) ? ed.GetString() : null;
            var sourceUrl = element.TryGetProperty("sourceUrl", out var su) ? su.GetString() : null;

            var nameNormalized = CompanyNameNormalizer.Normalize(rawName);
            var dedupKey = SourceCandidate.ComputeDedupKey(nameNormalized, partitaIva, emailDomain);

            if (!seenInBatch.Add(dedupKey) || await candidateRepository.GetByDedupKeyAsync(dedupKey, cancellationToken) is not null)
            {
                duplicates++;
                continue;
            }

            var candidate = SourceCandidate.Create(vertical.Id, rawName, partitaIva, emailDomain, element.GetRawText(), sourceName, sourceUrl);
            await candidateRepository.AddAsync(candidate, cancellationToken);
            created++;
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return new McpAddCandidatesResultDto(created, duplicates);
    }

    [McpServerTool(Name = "outreach_list_candidates"), Description("Elenca i candidati di un verticale, filtrabili per stato, paginati.")]
    public static async Task<McpSourceCandidatePageDto> ListCandidates(
        ISourceCandidateRepository candidateRepository,
        IVerticalRepository verticalRepository,
        string verticalKey,
        [Description("Nuovo, Promosso, Duplicato, Scartato.")] string? status = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var vertical = await verticalRepository.GetByKeyAsync(VerticalMcpTools.NormalizeKey(verticalKey), cancellationToken)
            ?? throw new McpException($"Verticale '{verticalKey}' non trovato.");

        CandidateStatus? statusValue = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<CandidateStatus>(status, true, out var parsed))
            {
                throw new McpException($"status '{status}' non valido.");
            }
            statusValue = parsed;
        }

        var result = await candidateRepository.SearchAsync(new SourceCandidateSearchQuery(vertical.Id, statusValue, page, pageSize), cancellationToken);
        return new McpSourceCandidatePageDto(result.Items.Select(ToDto).ToList(), result.TotalCount, result.Page, result.PageSize);
    }

    [McpServerTool(Name = "outreach_promote_candidate"), Description(
        "Promuove un candidato ad Azienda. Se un'azienda con lo stesso nome normalizzato esiste già nel verticale, il candidato è marcato Duplicato e punta a quella — mai una seconda azienda.")]
    public static async Task<McpSourceCandidateDto> PromoteCandidate(
        ISourceCandidateRepository candidateRepository,
        CandidatePromotionService promotionService,
        string candidateId,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(candidateId);
        var candidate = await candidateRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new McpException($"Candidato {candidateId} non trovato.");

        try
        {
            await promotionService.PromoteAsync(candidate, cancellationToken);
        }
        catch (InvalidOperationException ex)
        {
            throw new McpException(ex.Message, ex);
        }

        return ToDto(candidate);
    }

    [McpServerTool(Name = "outreach_discard_candidate"), Description("Scarta un candidato con un motivo — non verrà mai promosso.")]
    public static async Task<McpSourceCandidateDto> DiscardCandidate(
        ISourceCandidateRepository candidateRepository,
        IUnitOfWork unitOfWork,
        string candidateId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var id = ParseGuidOrThrow(candidateId);
        var candidate = await candidateRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new McpException($"Candidato {candidateId} non trovato.");

        try
        {
            candidate.Discard(reason);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new McpException(ex.Message, ex);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return ToDto(candidate);
    }

    private static JsonDocument ParseCandidatesJsonOrThrow(string candidatesJson)
    {
        try
        {
            return JsonDocument.Parse(candidatesJson);
        }
        catch (JsonException ex)
        {
            throw new McpException($"candidatesJson non è JSON valido: {ex.Message}", ex);
        }
    }

    private static Guid ParseGuidOrThrow(string value) =>
        Guid.TryParse(value, out var id) ? id : throw new McpException($"candidateId '{value}' non è un Guid valido.");

    private static McpSourceCandidateDto ToDto(SourceCandidate c) => new(
        c.Id, c.VerticalId, c.RawName, c.PartitaIva, c.EmailDomain, c.SourceName, c.SourceUrl,
        c.DedupKey, c.Status.ToString(), c.PromotedToAziendaId, c.DiscardReason, c.CreatedAt);
}
