using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using GECO.Omni.Istruttoria.Core.Definizioni;
using Xunit;
using Xunit.Abstractions;

namespace GECO.Omni.Cqs.Motore.Tests;

/// <summary>
/// Matrice di copertura: quanti confronti <c>bloccanti</c> si applicano davvero a ciascuna variante
/// (Punto 3, `ORDINE-LAVORO-PRODOTTO-CQS.md`, 31 agosto 2026 — "il numero che risponde a 'cosa
/// controllate?' quando lo chiede un istituto"). Calcolata dalla definizione reale caricata
/// (`cqs.yaml`+`documenti.yaml`), mai a mano: la scoperta che ha reso necessaria questa misura (4
/// regole D1.3 sempre "indeterminato" su ogni pratica pensionato, invisibili perché fallivano in
/// silenzio) è la prova che una tabella scritta a mano invecchia male.
///
/// Un confronto è "applicabile" a una variante quando:
/// - <see cref="Confronto.ApplicaPerVariante"/> è dichiarata → il valore lì (V34 garantisce che copra
///   sempre ogni variante dichiarata);
/// - altrimenti, per un confronto <c>presenza</c> → il documento richiesto è nella checklist di quella
///   variante (comuni ∪ per_variante) — se non lo è mai, il confronto bloccherebbe sempre, non solo
///   "non applicabile" (nessun caso reale oggi, verificato: zero confronti presenza in cqs.yaml);
/// - altrimenti (tolleranza/uguaglianza/espressione) → OGNI campo referenziato (il campo dichiarato, o
///   ogni identificatore dell'espressione che non sia una variabile di contesto/funzione/letterale) è
///   dichiarato da almeno un documento della checklist di quella variante. Un campo il cui UNICO
///   documento sorgente non è mai nella checklist di quella variante rende il confronto strutturalmente
///   sempre "indeterminato" per quella variante — non un dato che capita di mancare, un concetto che
///   per quella platea non si pone (lo stesso criterio scritto accanto a V34).
///
/// "Applicabile" qui è una proprietà STRUTTURALE (il concetto esiste per quella platea), non una
/// previsione che il confronto risolverà "ok"/"violato" su una pratica specifica — un campo applicabile
/// può comunque risultare "indeterminato" per un'estrazione fallita, e DEVE restare visibile in quel
/// caso (vedi il criterio accanto a V34): questa matrice misura la prima proprietà, non la seconda.
/// </summary>
public sealed class CoperturaConfrontiPerVarianteTests(ITestOutputHelper output)
{
    private static readonly Lazy<DefinizioneFascicolo> Definizione = new(DefinizioniDiRepoTools.Cqs);

    /// <summary>Nome campo (reale o concetto canonico) → id dei documenti che possono fornirlo.</summary>
    private static Dictionary<string, HashSet<string>> CampoADocumenti(DefinizioneFascicolo d)
    {
        var mappa = new Dictionary<string, HashSet<string>>();
        void Aggiungi(string campo, string documentoId)
        {
            if (!mappa.TryGetValue(campo, out var set))
                mappa[campo] = set = [];
            set.Add(documentoId);
        }

        foreach (var doc in d.Documenti)
            foreach (var campo in doc.Campi)
                Aggiungi(campo.Nome, doc.Id);
        foreach (var concetto in d.ConcettiCanonici)
            foreach (var alias in concetto.Da)
                Aggiungi(concetto.Nome, alias.DocumentoId);

        return mappa;
    }

    private static HashSet<string> CampiRiferiti(Confronto c)
    {
        var campi = new HashSet<string>();
        if (c.Campo is { Length: > 0 } campo)
            campi.Add(campo);
        if (c.Espressione is { Length: > 0 } espressione)
        {
            foreach (var t in Tokenizer.Tokenizza(espressione))
            {
                if (t.Tipo != TipoToken.Identificatore)
                    continue;
                if (VocabolarioEspressioni.LetteraliRiservati.Contains(t.Testo)) continue;
                if (VocabolarioEspressioni.VariabiliContesto.Contains(t.Testo)) continue;
                if (VocabolarioEspressioni.FunzioniAmmesse.Contains(t.Testo)) continue;
                campi.Add(t.Testo);
            }
        }
        return campi;
    }

    private static bool Applicabile(Confronto c, string varianteId, IReadOnlyDictionary<string, HashSet<string>> campoADocumenti, IReadOnlyDictionary<string, HashSet<string>> checklistPerVariante)
    {
        if (c.ApplicaPerVariante is { Count: > 0 } mappa)
            return mappa.GetValueOrDefault(varianteId, false);

        var checklist = checklistPerVariante[varianteId];

        if (c.Tipo == TipoConfrontoValori.Presenza)
            return c.RichiediDocumento is null || checklist.Contains(c.RichiediDocumento);

        var campi = CampiRiferiti(c);
        return campi.Count == 0 || campi.All(campo => campoADocumenti.TryGetValue(campo, out var docs) && docs.Overlaps(checklist));
    }

    [Fact]
    public void Matrice_copertura_bloccanti_per_variante_e_conforme_allattesa()
    {
        var d = Definizione.Value;
        var campoADocumenti = CampoADocumenti(d);
        var checklistPerVariante = d.Varianti.ToDictionary(
            v => v.Id,
            v => new HashSet<string>(d.Checklist.Comuni.Concat(d.Checklist.PerVariante.GetValueOrDefault(v.Id, []))));

        var bloccanti = d.Confronti.Where(c => c.Gravita == GravitaValori.Bloccante).OrderBy(c => c.Id, StringComparer.Ordinal).ToList();
        var varianti = d.Varianti.Select(v => v.Id).ToList();

        var righe = "Confronto".PadRight(38) + string.Concat(varianti.Select(v => v.PadRight(20)));
        output.WriteLine(righe);
        var conteggioPerVariante = varianti.ToDictionary(v => v, _ => 0);

        foreach (var c in bloccanti)
        {
            var celle = new List<string>();
            foreach (var v in varianti)
            {
                var applicabile = Applicabile(c, v, campoADocumenti, checklistPerVariante);
                if (applicabile) conteggioPerVariante[v]++;
                celle.Add((applicabile ? "SI" : "no").PadRight(20));
            }
            output.WriteLine(c.Id.PadRight(38) + string.Concat(celle));
        }

        output.WriteLine("");
        output.WriteLine($"Totale confronti bloccanti: {bloccanti.Count}");
        foreach (var v in varianti)
            output.WriteLine($"  applicabili a '{v}': {conteggioPerVariante[v]}");

        // Verificato leggendo l'output di questo stesso test. Storico (per capire le variazioni, non da
        // ripristinare):
        //  - 31 agosto 2026, dopo le 4 regole D1.3 guardate (prima versione, SBAGLIATA — vedi sotto):
        //    27 bloccanti, 22/20/18.
        //  - 31 agosto 2026, stesso giorno, dopo lo split di 'documento-non-emesso-nel-futuro' (nome
        //    condiviso DataEmissione/ValiditaGiorni corretto): 28 bloccanti, 22/19/17.
        //  - 31 agosto 2026, stesso giorno, TROVATO RIGIRANDO IL GATE DAL VIVO su 288-cabrini (statale):
        //    le 4 regole D1.3 erano guardate {privato:true, pubblico:true, pensionato:false} — SBAGLIATO,
        //    verificato sulla checklist reale: dipendente-pubblico non ha busta-paga/certificato-
        //    stipendio-quota-cedibile più di quanto non li abbia il pensionato (usa AllegatoB1Noipa).
        //    Corrette a {privato:true, pubblico:false, pensionato:false}; guardato anche
        //    netto-certificato-quadra (stesso motivo, mai guardato prima), e coerenza-reddito-pensione/
        //    quadratura-cessioni-quota-residua (pensionato-only, mai guardati prima, stesso rumore
        //    osservato dal vivo sul caso 17) → 28 bloccanti, 22/15/17. Il calo di dipendente-pubblico
        //    (19→15) è la correzione di un errore introdotto lo stesso giorno, non una regressione.
        //
        // Un valore diverso da questi significa che un confronto nuovo, o una guardia nuova, ha cambiato
        // la copertura reale — aggiornare qui SOLO dopo aver capito perché, mai per far tornare il
        // numero. LEZIONE (da applicare a ogni guardia futura): verificare il criterio sulla checklist
        // REALE di OGNI variante nominata — "dipendente" non è una categoria unica, dipendente-pubblico
        // e dipendente-privato hanno documenti diversi quanto dipendente-privato e pensionato.
        //
        // NOTA sui "no" residui (non ancora guardati — tolleranza/uguaglianza, mai "indeterminato" con
        // una sola fonte, vedi ConfrontoEngine.ValutaTolleranza): ragione-sociale-datore-coerente/
        // partita-iva-datore-coerente/tfr-coerente restano "vacuamente ok" su privato-only per
        // costruzione, non producono rumore — nessuna correzione necessaria.
        //
        //  - 1 settembre 2026, Blocco B: nuovo confronto
        //    'cessioni-in-corso-corroborate-da-estratto-conto' (dipendente-pubblico only) — verificato
        //    sui fascicoli statale reali con una cessione già in corso (288-cabrini/304-treccani):
        //    AllegatoB1Noipa.CessioniODelegheInCorso ed EstrattoConto.AddebitiAltreRate coincidono al
        //    centesimo, mai confrontati prima → 29 bloccanti, 22/16/17. dipendente-pubblico sale da 15
        //    a 16, la platea con meno corroborazione prima di questo lavoro.
        Assert.Equal(29, bloccanti.Count);
        Assert.Equal(22, conteggioPerVariante["dipendente-privato"]);
        Assert.Equal(16, conteggioPerVariante["dipendente-pubblico"]);
        Assert.Equal(17, conteggioPerVariante["pensionato-inps"]);
    }
}
