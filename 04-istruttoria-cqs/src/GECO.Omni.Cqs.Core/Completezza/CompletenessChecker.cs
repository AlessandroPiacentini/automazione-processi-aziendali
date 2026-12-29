namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Checklist documentale obbligatoria per platea (§6 del documento sorgente) e generatore della
/// richiesta di integrazione. Nessuna dipendenza da un LLM.
///
/// <b>R5 Parte B</b>: la checklist "nucleo"
/// per platea (identità/CF/reddito/CU, invariata da prima) è estesa con i documenti "a valle"
/// richiesti dal prodotto per OGNI platea — <see cref="DocumentiAValle"/> — perché una pratica CQS
/// non è pronta per la delibera senza SECCI/atto di cessione/polizza/estratto conto, non solo senza
/// i documenti reddituali. Gli stessi 4 tipi ricorrono in tutte e 3 le liste sotto, portando i totali
/// a 9/8/9 — combaciano deliberatamente con il numero di documenti per platea del corpus realistico
/// (<c>data/cqs-demo/corpus/realistico/cqs-corpus/</c>, generato prima ma con la stessa identica
/// checklist "prodotto" in mente).
/// </summary>
public sealed class CompletenessChecker : ICompletenessChecker
{
    private static readonly IReadOnlyList<TipoDocumento> DocumentiAValle =
    [
        TipoDocumento.EstrattoConto,
        TipoDocumento.Secci,
        TipoDocumento.AttoCessioneBenestare,
        TipoDocumento.PolizzaVitaImpiego,
    ];

    private static readonly IReadOnlyDictionary<Platea, IReadOnlyList<TipoDocumento>> Checklist = new Dictionary<Platea, IReadOnlyList<TipoDocumento>>
    {
        [Platea.DipendentePrivato] =
        [
            TipoDocumento.DocumentoIdentita,
            TipoDocumento.CodiceFiscale,
            TipoDocumento.BustaPaga,
            TipoDocumento.CertificazioneUnica,
            TipoDocumento.CertificatoStipendioQuotaCedibile,
            .. DocumentiAValle,
        ],
        [Platea.DipendentePubblicoNoiPA] =
        [
            TipoDocumento.DocumentoIdentita,
            TipoDocumento.CodiceFiscale,
            TipoDocumento.AllegatoB1Noipa,
            TipoDocumento.CertificazioneUnica,
            .. DocumentiAValle,
        ],
        [Platea.PensionatoInps] =
        [
            TipoDocumento.DocumentoIdentita,
            TipoDocumento.CodiceFiscale,
            TipoDocumento.ObisM,
            TipoDocumento.ComunicazioneCedibilitaInps,
            TipoDocumento.CertificazioneUnica,
            .. DocumentiAValle,
        ],
    };

    /// <inheritdoc/>
    public CompletezzaResult Verifica(Pratica pratica)
    {
        var obbligatori = Checklist[pratica.Platea];
        var presenti = pratica.Documenti.Select(d => d.Tipo).ToHashSet();

        var mancanti = obbligatori.Where(tipo => !presenti.Contains(tipo)).ToList();
        var completa = mancanti.Count == 0;

        var testoIntegrazione = completa
            ? string.Empty
            : GeneraRichiestaIntegrazione(pratica, mancanti);

        return new CompletezzaResult(
            Completa: completa,
            Mancanti: mancanti,
            Incoerenze: [],
            RichiestaIntegrazioneTesto: testoIntegrazione);
    }

    private static string GeneraRichiestaIntegrazione(Pratica pratica, IReadOnlyList<TipoDocumento> mancanti)
    {
        var elenco = string.Join(", ", mancanti.Select(t => t.DisplayName()));
        return $"Per completare la pratica {pratica.Id} è necessario integrare i seguenti documenti: {elenco}.";
    }
}
