namespace GECO.Omni.Istruttoria.Core.Definizioni;

/// <summary>
/// Un confronto proposto dal passo 4 del compositore guidato (`docs/plans/istruttoria-libreria-prodotti-spec.md`
/// §5.2) — non ancora un <see cref="Confronto"/> reale finché l'utente non lo conferma spuntandolo.
/// </summary>
public sealed record ConfrontoProposto(
    string NomeCampo,
    IReadOnlyList<string> DocumentiCoinvolti,
    string Tipo,
    double? TolleranzaRelativa,
    IReadOnlyList<string>? Normalizza,
    bool Critico,
    bool Precompilato);

/// <summary>
/// Propone i confronti incrociati per una lista di documenti selezionati (spec §5.2) — il passo che
/// "vale tutta la funzionalità" del compositore: trasforma la parte più difficile di scrivere una
/// definizione (sapere quali confronti hanno senso) in una lista da spuntare.
///
/// Algoritmo esatto dalla spec:
/// 1. Raggruppa i campi dei documenti selezionati per nome logico.
/// 2. Tiene i gruppi con ≥2 documenti distinti **e stesso periodo** (un gruppo mensile e uno annuo per
///    lo stesso nome producono due proposte separate, mai una — è la stessa disciplina di §3.3/V24).
/// 3. <c>decimal</c>/<c>int</c> → propone tolleranza (5% di default, 15% se il gruppo include un
///    documento della famiglia "bancari" — i valori bancari sono tipicamente meno precisi/aggiornati).
/// 4. <c>string</c> → propone uguaglianza con normalizzazione maiuscolo + senza spazi.
/// 5. Ordina per quanto è probabile che sia interessante: campi <c>critico</c> in cima, poi per numero
///    di documenti coinvolti.
/// 6. Precompila spuntati solo i campi <c>critico</c>.
/// </summary>
public static class ProponiConfrontiService
{
    /// <param name="documenti">I documenti selezionati al passo 3 del compositore (già risolti — catalogo o inline).</param>
    public static IReadOnlyList<ConfrontoProposto> Proponi(IReadOnlyList<DocumentoDefinito> documenti)
    {
        var perNome = new Dictionary<string, List<(string DocId, CampoDefinito Campo)>>();
        foreach (var doc in documenti)
        {
            foreach (var campo in doc.Campi)
            {
                if (!perNome.TryGetValue(campo.Nome, out var lista))
                {
                    lista = [];
                    perNome[campo.Nome] = lista;
                }

                lista.Add((doc.Id, campo));
            }
        }

        var proposte = new List<ConfrontoProposto>();
        foreach (var (nome, occorrenze) in perNome)
        {
            // Stesso periodo: un campo con lo stesso nome ma periodo diverso su documenti diversi (es.
            // RitenuteIrpef mensile vs annuo, cfr. CatalogoLoader.ValidaV24) resta due gruppi separati —
            // proporre un confronto FRA periodi diversi produrrebbe esattamente il falso positivo che
            // il filtro per periodo esiste per evitare.
            foreach (var gruppoPeriodo in occorrenze.GroupBy(o => o.Campo.Periodo))
            {
                var docsGruppo = gruppoPeriodo.Select(o => o.DocId).Distinct().ToList();
                if (docsGruppo.Count < 2)
                    continue;

                var tipoCampo = gruppoPeriodo.First().Campo.Tipo;
                var critico = gruppoPeriodo.Any(o => o.Campo.Critico);
                var contieneBancario = docsGruppo
                    .Select(id => documenti.First(d => d.Id == id).Famiglia)
                    .Any(f => f == FamigliaValori.Bancari);

                if (tipoCampo is TipoCampoValori.Decimale or TipoCampoValori.Intero)
                {
                    proposte.Add(new ConfrontoProposto(
                        nome, docsGruppo, TipoConfrontoValori.Tolleranza, contieneBancario ? 0.15 : 0.05, null, critico, critico));
                }
                else if (tipoCampo == TipoCampoValori.Stringa)
                {
                    proposte.Add(new ConfrontoProposto(
                        nome, docsGruppo, TipoConfrontoValori.Uguaglianza, null, ["maiuscolo", "senza_spazi"], critico, critico));
                }
                // date/bool: nessuna proposta — un confronto per uguaglianza esatta su una data ha
                // raramente senso automatico (formati diversi), lasciato al passo "aggiungi una regola
                // tua" (spec §5.2) invece di una proposta rumorosa.
            }
        }

        return proposte
            .OrderByDescending(p => p.Critico)
            .ThenByDescending(p => p.DocumentiCoinvolti.Count)
            .ThenBy(p => p.NomeCampo, StringComparer.Ordinal)
            .ToList();
    }
}
