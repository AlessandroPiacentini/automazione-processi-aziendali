namespace GECO.Omni.Istruttoria;

/// <summary>
/// Esito del controllo di completezza documentale rispetto alla checklist della variante attiva.
/// Blocco 1: prima di questo punto
/// l'esito portava solo <see cref="Mancanti"/> — mai l'elenco dei richiesti, mai quelli presenti, mai
/// quelli inattesi. <see cref="Richiesti"/> è la checklist risolta (comuni ∪ per-variante, stesso calcolo
/// di prima, ora esposto). <see cref="Presenti"/> è il sottoinsieme di <see cref="Richiesti"/> già
/// nella pratica. <see cref="Inattesi"/> sono i documenti della pratica che NON compaiono nella
/// checklist della variante — prima di questo punto <c>Verifica</c> calcolava solo
/// <c>richiesti − presenti</c>, mai <c>presenti − richiesti</c>: un documento estraneo o sbagliato
/// passava in silenzio. Un inatteso non è mai bloccante (mancante lo resta) — un documento in più non
/// invalida una pratica, ma va detto (Banca Esempio: "se è corretto fra quelli richiesti").
/// </summary>
public sealed record EsitoCompletezza(
    bool Completa,
    IReadOnlyList<string> Mancanti,
    string RichiestaIntegrazioneTesto,
    IReadOnlyList<string> Richiesti,
    IReadOnlyList<string> Presenti,
    IReadOnlyList<string> Inattesi);

/// <summary>Verifica la completezza documentale rispetto a <c>Checklist</c> — sostituisce <c>CompletenessChecker</c> cablato per platea.</summary>
public interface IDefinizioneCompletenessChecker
{
    /// <summary>Verifica la pratica rispetto alla checklist di <paramref name="variante"/>.</summary>
    EsitoCompletezza Verifica(IReadOnlyCollection<string> documentiPresenti, string variante);
}

/// <inheritdoc cref="IDefinizioneCompletenessChecker"/>
public sealed class DefinizioneCompletenessChecker(DefinizioneFascicolo definizione) : IDefinizioneCompletenessChecker
{
    /// <inheritdoc />
    public EsitoCompletezza Verifica(IReadOnlyCollection<string> documentiPresenti, string variante)
    {
        var richiesti = definizione.Checklist.Comuni
            .Concat(definizione.Checklist.PerVariante.GetValueOrDefault(variante, []))
            .Distinct()
            .ToList();

        var mancanti = richiesti.Where(id => !documentiPresenti.Contains(id)).ToList();
        var presenti = richiesti.Where(id => documentiPresenti.Contains(id)).ToList();
        var inattesi = documentiPresenti.Where(id => !richiesti.Contains(id)).Distinct().ToList();
        var completa = mancanti.Count == 0;
        var testo = completa ? "" : GeneraRichiestaIntegrazione(mancanti);

        return new EsitoCompletezza(completa, mancanti, testo, richiesti, presenti, inattesi);
    }

    private string GeneraRichiestaIntegrazione(IReadOnlyList<string> mancanti)
    {
        var nomi = mancanti.Select(id => definizione.Documenti.FirstOrDefault(d => d.Id == id)?.Nome ?? id);
        return $"Per completare il fascicolo '{definizione.Nome}' è necessario integrare i seguenti documenti: {string.Join(", ", nomi)}.";
    }
}
