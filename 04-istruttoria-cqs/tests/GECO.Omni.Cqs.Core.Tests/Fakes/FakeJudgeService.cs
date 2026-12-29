using GECO.Omni.Judge;

namespace GECO.Omni.Cqs.Core.Tests.Fakes;

/// <summary>
/// Fake di <see cref="IJudgeService"/> per i test del gate di coerenza: <c>JudgeAsync</c> restituisce
/// l'esito precostituito passato al costruttore e registra l'ultima richiesta ricevuta. Gli altri
/// membri non sono usati da <see cref="CoerenzaDocumentaleGate"/> e lanciano <see cref="NotSupportedException"/>.
/// </summary>
internal sealed class FakeJudgeService(JudgmentResult rispostaFissa) : IJudgeService
{
    public JudgmentRequest? UltimaRichiesta { get; private set; }

    public Task<JudgmentResult> JudgeAsync(JudgmentRequest request, CancellationToken ct = default)
    {
        UltimaRichiesta = request;
        return Task.FromResult(rispostaFissa);
    }

    public Task<string> OpenCaseAsync(string tenantId, JudgmentSubject subject, string rubricId, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task AppendEvidenceAsync(string tenantId, string caseId, IReadOnlyList<Evidence> evidence, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task<JudgmentResult> AdjudicateCaseAsync(string tenantId, string caseId, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task RecordFeedbackAsync(
        string tenantId, string verdictId, VerdictFeedback feedback, string? criterionId = null, CancellationToken ct = default) =>
        throw new NotSupportedException();
}
