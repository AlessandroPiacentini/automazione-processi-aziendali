using GECO.Omni.Cqs;

namespace GECO.Omni.Cqs.Tools.Tests.Fakes;

/// <summary>Fake di <see cref="IDocumentExtractor"/>: restituisce i campi precostituiti (o lancia <paramref name="eccezioneDaLanciare"/>, per simulare G5) e registra gli argomenti dell'ultima chiamata.</summary>
internal sealed class FakeDocumentExtractor(IReadOnlyList<CampoEstratto> campiFissi, Exception? eccezioneDaLanciare = null) : IDocumentExtractor
{
    public TipoDocumento? UltimoTipo { get; private set; }
    public string? UltimoDocumentoFonteId { get; private set; }
    public string? UltimoNomeFile { get; private set; }

    public Task<IReadOnlyList<CampoEstratto>> EstraiCampiAsync(
        Stream contenuto, TipoDocumento tipo, string documentoFonteId, string? nomeFile = null, CancellationToken ct = default)
    {
        UltimoTipo = tipo;
        UltimoDocumentoFonteId = documentoFonteId;
        UltimoNomeFile = nomeFile;
        if (eccezioneDaLanciare is not null)
            throw eccezioneDaLanciare;
        return Task.FromResult(campiFissi);
    }
}

/// <summary>
/// Fake di <see cref="IDocumentExtractor"/> con campi diversi per documento (per <c>documentoFonteId</c>)
/// e un ritardo artificiale prima di restituire — usato per allargare deterministicamente la finestra
/// di concorrenza nei test sulla race di persistenza di <see cref="EstraiDocumentoTool"/> (vedi
/// <c>EstraiDocumentoToolConcurrencyTests</c>): senza ritardo, due estrazioni concorrenti su documenti
/// diversi della stessa pratica potrebbero completarsi troppo in fretta perché il test eserciti in modo
/// affidabile la sovrapposizione lettura-modifica-scrittura che si vuole verificare.
/// </summary>
internal sealed class FakeDelayedMultiDocumentExtractor(
    IReadOnlyDictionary<string, IReadOnlyList<CampoEstratto>> campiPerDocumento, TimeSpan ritardo) : IDocumentExtractor
{
    public async Task<IReadOnlyList<CampoEstratto>> EstraiCampiAsync(
        Stream contenuto, TipoDocumento tipo, string documentoFonteId, string? nomeFile = null, CancellationToken ct = default)
    {
        await Task.Delay(ritardo, ct);
        return campiPerDocumento.TryGetValue(documentoFonteId, out var campi) ? campi : [];
    }
}

/// <summary>Fake di <see cref="ICompletenessChecker"/>: restituisce l'esito precostituito.</summary>
internal sealed class FakeCompletenessChecker(CompletezzaResult rispostaFissa) : ICompletenessChecker
{
    public Pratica? UltimaPratica { get; private set; }

    public CompletezzaResult Verifica(Pratica pratica)
    {
        UltimaPratica = pratica;
        return rispostaFissa;
    }
}

/// <summary>Fake di <see cref="IQuotaCedibileCalculator"/>: restituisce l'esito precostituito, registra l'ultima richiesta.</summary>
internal sealed class FakeQuotaCedibileCalculator(QuotaCedibileResult rispostaFissa) : IQuotaCedibileCalculator
{
    public QuotaCedibileRequest? UltimaRichiesta { get; private set; }

    public QuotaCedibileResult Calcola(QuotaCedibileRequest request)
    {
        UltimaRichiesta = request;
        return rispostaFissa;
    }
}

/// <summary>Fake di <see cref="ICoerenzaDocumentaleGate"/>: restituisce l'esito precostituito.</summary>
internal sealed class FakeCoerenzaDocumentaleGate(CoerenzaResult rispostaFissa) : ICoerenzaDocumentaleGate
{
    public Pratica? UltimaPratica { get; private set; }

    public Task<CoerenzaResult> ValutaAsync(Pratica pratica, CancellationToken ct = default)
    {
        UltimaPratica = pratica;
        return Task.FromResult(rispostaFissa);
    }
}

/// <summary>Fake di <see cref="IFascicoloBuilder"/>: restituisce l'esito precostituito.</summary>
internal sealed class FakeFascicoloBuilder(FascicoloResult rispostaFissa) : IFascicoloBuilder
{
    public Pratica? UltimaPratica { get; private set; }

    public Task<FascicoloResult> GeneraAsync(Pratica pratica, CancellationToken ct = default)
    {
        UltimaPratica = pratica;
        return Task.FromResult(rispostaFissa);
    }
}

/// <summary>Fake di <see cref="ICqsAuditTrail"/>: registra ogni chiamata per le asserzioni dei test (FASE 10).</summary>
internal sealed class FakeCqsAuditTrail : ICqsAuditTrail
{
    public List<(string PraticaId, string NomeTool, string Actor, string Esito)> ChiamateTool { get; } = [];
    public List<(string PraticaId, DocumentoPratica Documento, CampoEstratto Campo, string Actor)> Estrazioni { get; } = [];
    public List<(string PraticaId, string RubricId, string Outcome, string Actor)> VerdettiJudge { get; } = [];

    public Task RegistraChiamataToolAsync(string praticaId, string nomeTool, string actor, string esito, CancellationToken ct = default)
    {
        ChiamateTool.Add((praticaId, nomeTool, actor, esito));
        return Task.CompletedTask;
    }

    public Task RegistraEstrazioneAsync(string praticaId, DocumentoPratica documento, CampoEstratto campo, string actor, CancellationToken ct = default)
    {
        Estrazioni.Add((praticaId, documento, campo, actor));
        return Task.CompletedTask;
    }

    public Task RegistraVerdettoJudgeAsync(string praticaId, string rubricId, string outcome, string actor, CancellationToken ct = default)
    {
        VerdettiJudge.Add((praticaId, rubricId, outcome, actor));
        return Task.CompletedTask;
    }
}
