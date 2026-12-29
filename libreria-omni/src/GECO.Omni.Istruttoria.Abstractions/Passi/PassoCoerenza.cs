using GECO.Omni.Judge;

namespace GECO.Omni.Istruttoria;

/// <summary>
/// F2.3 (22/09): servizio di passo tipizzato — valuta la coerenza documentale della pratica corrente
/// con <see cref="IJudgeService"/> e la rubrica dichiarata in <c>giudice.rubrica</c>. Adattatore sottile:
/// estratto da <c>ValutaCoerenzaTool</c> (Istruttoria.Tools, ora un guscio che chiama qui) — stessa
/// logica (nessun ensemble, una singola chiamata a <see cref="IJudgeService.JudgeAsync"/>; risoluzione
/// <c>giudice.rubrica</c> → <c>rubricId</c> via <see cref="Path.GetFileName(string)"/>, Tappa 1.1),
/// nessun comportamento cambiato. La validazione che il tool restituiva come <c>ErrorResult</c> (giudice
/// non attivo o rubrica non dichiarata) è ora un'eccezione <see cref="InvalidOperationException"/> con lo
/// stesso testo — il tool la intercetta già nel proprio catch generico.
/// </summary>
public sealed class PassoCoerenza(IJudgeService judgeService, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <param name="Coerente">Vero solo se il giudice non è stato bloccato dalla policy (<c>WasGated</c>) e il verdetto è <c>Pass</c>.</param>
    /// <param name="Incongruenze">Un rilievo per ogni criterio non superato (<c>CriterionId: Rationale</c>).</param>
    /// <param name="Motivazioni">Le decisioni di policy del giudice (<c>Action: Reason</c>).</param>
    /// <param name="NumeroRilievi">Numero totale dei rilievi del verdetto (usato dal tool per il conteggio nel log della chiamata).</param>
    public sealed record Risultato(bool Coerente, IReadOnlyList<string> Incongruenze, IReadOnlyList<string> Motivazioni, int NumeroRilievi);

    /// <summary>Ingresso: il tenant (per la richiesta al giudice), la pratica e la definizione attiva.</summary>
    /// <exception cref="InvalidOperationException">Il giudice non è attivo per la definizione, o non dichiara una rubrica.</exception>
    public async Task<Risultato> EseguiAsync(string tenantId, PraticaGenerica pratica, DefinizioneFascicolo definizione, CancellationToken ct = default)
    {
        if (!definizione.Giudice.Attivo || definizione.Giudice.Rubrica is not { Length: > 0 } rubricaId)
            throw new InvalidOperationException($"Il giudice di coerenza non è attivo per la definizione '{definizione.Id}'.");

        var subject = new JudgmentSubject.Custom(
            pratica.Id, "istruttoria-pratica",
            new Dictionary<string, string> { ["PraticaId"] = pratica.Id, ["Variante"] = pratica.Variante });

        // Tappa 1.1: `giudice.rubrica` è un percorso relativo al repo
        // (V17 lo valida come cartella), ma FileSystemRubricProvider risolve un rubricId, non un percorso
        // — combina root ("rubrics") + rubricId, quindi passare il valore verbatim cerca
        // "rubrics/rubrics/...", che non esiste mai. Solo l'ultimo segmento è l'id vero. Non tocca
        // `definizione.Giudice.Rubrica`: V17 continua a validare il percorso relativo così com'è nello YAML.
        var rubricId = Path.GetFileName(rubricaId);
        var request = new JudgmentRequest(tenantId, subject, rubricId, InlineEvidence: CostruisciEvidenze(pratica));
        var esito = await judgeService.JudgeAsync(request, ct);

        var coerente = !esito.Policy.WasGated && esito.Verdict.Outcome == VerdictOutcome.Pass;
        var incongruenze = esito.Verdict.Findings
            .Where(f => f.Outcome != VerdictOutcome.Pass)
            .Select(f => $"{f.CriterionId}: {f.Rationale}")
            .ToList();
        var motivazioni = esito.Policy.Decisions.Select(d => $"{d.Action}: {d.Reason}").ToList();

        return new Risultato(coerente, incongruenze, motivazioni, esito.Verdict.Findings.Count);
    }

    private IReadOnlyList<Evidence> CostruisciEvidenze(PraticaGenerica pratica) =>
        pratica.Documenti
            .SelectMany(documento => documento.Campi.Select(campo => CampoComeEvidenza(documento, campo)))
            .ToList();

    private Evidence CampoComeEvidenza(DocumentoGenerico documento, CampoEstrattoGenerico campo)
    {
        var contenuto = $"{documento.TipoDocumentoId} ({documento.Id}) — {campo.Nome} = {campo.Valore ?? "N/D"} " +
                         $"(confidence {campo.Confidence:P0}{(campo.Nota is null ? "" : $"; {campo.Nota}")})";

        return new Evidence(
            EvidenceId: $"{documento.Id}:{campo.Nome}",
            Kind: "istruttoria.campo-estratto",
            Source: $"documento:{documento.Id}",
            CollectedAt: _time.GetUtcNow(),
            Content: contenuto,
            StructuredContent: null,
            TokenEstimate: Math.Max(1, contenuto.Length / 4));
    }
}
