using GECO.Omni.Istruttoria;
using Xunit;

namespace GECO.Omni.Cqs.Parita.Tests;

/// <summary>
/// Fase D: tutte le definizioni prodotto in
/// <c>data/definizioni/prodotti/</c> devono passare V1-V25 — criterio di accettazione esplicito della
/// spec ("tutte valide (V1-V25); nessuna dichiarata 'verificato'").
/// </summary>
public class LibreriaProdottiValidaTests
{
    /// <summary>I 12 prodotti finanziari di riferimento della libreria (spec Fase D) — validati V1-V25 sotto.</summary>
    public static IEnumerable<object[]> IdProdotti() =>
    [
        ["cqs"], ["prestito-personale"], ["delega-pagamento"], ["prestito-finalizzato-auto"],
        ["prestito-finalizzato"], ["carta-credito-revolving"], ["consolidamento-debiti"],
        ["leasing-strumentale"], ["leasing-auto"], ["mutuo-ipotecario"], ["anticipo-tfs-tfr"], ["microcredito"],
    ];

    /// <summary>
    /// Prodotti che vivono nella stessa cartella per convenzione di percorso ma non appartengono
    /// concettualmente alla libreria di riferimento (demo commerciali, non validati V1-V25 qui) —
    /// `rapportino-fattura` è il
    /// primo. Elenco dichiarato esplicitamente: un nuovo file in questa cartella deve comparire QUI
    /// prima che il test sotto torni verde — mai un conteggio che si limita a "un numero in più".
    /// </summary>
    // Definizioni che appartengono alla LIBRERIA GECO.Omni (non a questo prodotto): se compaiono in questa cartella (ad es. nel monorepo
    // prima della separazione) non sono "non dichiarate", si ignorano.
    private static readonly IReadOnlyList<string> IdDefinizioniDiLibreria = ["rapportino-fattura"];

    [Theory]
    [MemberData(nameof(IdProdotti))]
    public void Ogni_prodotto_e_valido_V1_V25(string id)
    {
        var esito = DefinizioniDiRepo.Carica(id);
        Assert.True(esito.Validazione.Valida,
            $"{id}: " + string.Join("; ", esito.Validazione.Errori.Select(e => $"{e.Regola} (riga {e.Riga}): {e.Messaggio}")));
    }

    [Theory]
    [MemberData(nameof(IdProdotti))]
    public void Nessun_prodotto_e_dichiarato_verificato(string id)
    {
        var esito = DefinizioniDiRepo.Carica(id);
        Assert.NotEqual("verificato", esito.Definizione!.Attendibilita!.Livello);
    }

    /// <summary>
    /// Punto Policy Cliente — corretto dopo che un
    /// tredicesimo file (`rapportino-fattura.yaml`, sessione concorrente) ha rotto la vecchia forma
    /// "conta e confronta con un numero" due volte di seguito (prima un 12 fisso, poi un conteggio
    /// derivato). Confronta l'INSIEME dei file realmente presenti con l'unione dei due elenchi
    /// dichiarati sopra (riferimento + demo) — un prodotto legittimo in più resta una decisione visibile
    /// (va aggiunto a uno dei due elenchi), ma il fallimento nomina ESATTAMENTE quale file è comparso o
    /// sparito, non solo "il conteggio non torna".
    /// </summary>
    [Fact]
    public void I_file_prodotto_combaciano_con_lelenco_dichiarato()
    {
        var cartella = RepoRoot.Combina("data", "definizioni", "prodotti");
        var presenti = Directory.GetFiles(cartella, "*.yaml")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(id => !IdDefinizioniDiLibreria.Contains(id))
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();
        var dichiarati = IdProdotti().Select(o => (string)o[0])
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();

        var inPiu = presenti.Except(dichiarati).ToList();
        var mancanti = dichiarati.Except(presenti).ToList();
        Assert.True(inPiu.Count == 0 && mancanti.Count == 0,
            $"File presenti in data/definizioni/prodotti/ ma non dichiarati (aggiungili a IdProdotti()): [{string.Join(", ", inPiu)}]. " +
            $"File dichiarati ma non trovati su disco: [{string.Join(", ", mancanti)}].");
    }
}
