using GECO.Omni.Cqs;
using GECO.Omni.Judge;

namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Gate di coerenza documentale (FASE 4.4 del piano): valuta una <see cref="Pratica"/> con la
/// rubrica <see cref="RubricId"/> tramite <see cref="IJudgeService"/> e traduce l'esito in un
/// <see cref="CoerenzaResult"/>. Un esito <see cref="PolicyOutcome.WasGated"/> significa che la
/// pratica <b>non avanza</b>: la coerenza chiama <see cref="IJudgeService.JudgeAsync"/>, mai
/// delibera da sola (§4 Appendice B del piano — «la macchina non delibera mai il credito da sola»).
///
/// <b>Ensemble (<c>cqs-task-giudice-robusto.md</c>, finding 05)</b>: il giudizio non è una singola
/// chiamata a <see cref="IJudgeService.JudgeAsync"/> ma <see cref="CoerenzaEnsembleOptions.Size"/>
/// chiamate indipendenti in parallelo sullo stesso input — misurato che, a parità di input e
/// modello (<c>gpt-4.1</c>), il verdetto del giudice non è deterministico (3 Gate su 4 run
/// identici sul fascicolo 05). Le run sono combinate secondo
/// <see cref="CoerenzaEnsembleOptions.Mode"/>: solo questo gate esegue run ripetute — nessun altro
/// tool/gate CQS lo fa. Applicato solo alla coerenza perché è l'unico giudizio i cui esiti negativi
/// non sono recuperabili da un secondo riscontro deterministico (a differenza, es., del confronto
/// cross-documento in <c>CrossDocumentReconciler</c>).
/// </summary>
public sealed class CoerenzaDocumentaleGate(IJudgeService judgeService, CoerenzaEnsembleOptions? ensembleOptions = null) : ICoerenzaDocumentaleGate
{
    /// <summary>Identificativo della rubrica Judge applicata (<c>rubrics/cqs-coerenza-documentale/1.0.0.json</c>).</summary>
    public const string RubricId = "cqs-coerenza-documentale";

    private readonly CoerenzaEnsembleOptions _ensembleOptions = ensembleOptions ?? new CoerenzaEnsembleOptions();

    /// <summary>
    /// Valuta la coerenza documentale della pratica eseguendo l'ensemble di giudizi indipendenti
    /// (vedi il commento XML sulla classe). Le evidenze sono i campi già estratti nei
    /// <see cref="DocumentoPratica.Campi"/> di ogni documento della pratica, ciascuno con la propria
    /// provenienza e confidence — identiche per tutte le run dell'ensemble.
    /// </summary>
    public async Task<CoerenzaResult> ValutaAsync(Pratica pratica, CancellationToken ct = default)
    {
        var subject = new JudgmentSubject.Custom(
            pratica.Id,
            "cqs-pratica",
            new Dictionary<string, string>
            {
                ["PraticaId"] = pratica.Id,
                ["Platea"] = pratica.Platea.ToString(),
            });

        var request = new JudgmentRequest(
            pratica.TenantId, subject, RubricId, InlineEvidence: CostruisciEvidenze(pratica));

        // Le Size run sono indipendenti (stesso input, stesso judge) ed eseguite in parallelo: la
        // latenza del gate resta quella di una singola chiamata, il costo scala di Size volte.
        var runs = await Task.WhenAll(Enumerable.Range(0, _ensembleOptions.Size)
            .Select(_ => judgeService.JudgeAsync(request, ct)));

        var esitiPerRun = runs
            .Select(esito => (Esito: esito, Gated: esito.Policy.WasGated || esito.Verdict.Outcome != VerdictOutcome.Pass))
            .ToList();
        var numeroGate = esitiPerRun.Count(r => r.Gated);

        var gated = _ensembleOptions.Mode switch
        {
            CoerenzaEnsembleMode.AnyOf => numeroGate >= 1,
            CoerenzaEnsembleMode.MajorityOf => numeroGate * 2 > runs.Length,
            _ => throw new InvalidOperationException($"Modalità ensemble non gestita: {_ensembleOptions.Mode}."),
        };
        var coerente = !gated;

        var incongruenze = esitiPerRun
            .SelectMany(r => r.Esito.Verdict.Findings
                .Where(finding => finding.Outcome != VerdictOutcome.Pass)
                .Select(finding => $"{finding.CriterionId}: {finding.Rationale}"))
            .Distinct()
            .ToList();

        var motivazioni = esitiPerRun
            .SelectMany((r, i) => r.Esito.Policy.Decisions
                .Select(decisione => $"[run {i + 1}/{runs.Length}] {decisione.Action}: {decisione.Reason}"))
            .Prepend($"Ensemble: {numeroGate}/{runs.Length} run in Gate (modalità {_ensembleOptions.Mode}) → esito {(gated ? "Gate" : "Pass")}.")
            .ToList();

        return new CoerenzaResult(coerente, incongruenze, motivazioni);
    }

    private static IReadOnlyList<Evidence> CostruisciEvidenze(Pratica pratica) =>
        pratica.Documenti
            .SelectMany(documento => documento.Campi.Select(campo => CampoComeEvidenza(documento, campo)))
            .ToList();

    private static Evidence CampoComeEvidenza(DocumentoPratica documento, CampoEstratto campo)
    {
        var contenuto = $"{documento.Tipo} ({documento.Id}) — {campo.Nome} = {campo.Valore ?? "N/D"} " +
                         $"(confidence {campo.Confidence:P0}{(campo.Nota is null ? "" : $"; {campo.Nota}")})";

        return new Evidence(
            EvidenceId: $"{documento.Id}:{campo.Nome}",
            Kind: "cqs.campo-estratto",
            Source: $"documento:{documento.Id}",
            CollectedAt: DateTimeOffset.UtcNow,
            Content: contenuto,
            StructuredContent: null,
            TokenEstimate: Math.Max(1, contenuto.Length / 4));
    }
}
