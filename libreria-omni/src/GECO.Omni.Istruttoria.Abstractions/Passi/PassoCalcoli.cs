namespace GECO.Omni.Istruttoria;

/// <summary>
/// F2.3 (22/09): servizio di passo tipizzato — esegue uno dei <c>calcoli[]</c> della definizione attiva
/// (es. quota cedibile) sui valori consolidati della pratica. Adattatore sottile su
/// <see cref="CalcoloRunner"/> e <see cref="ConsolidamentoPratica"/> (Istruttoria.Abstractions, motori
/// puri): estratto da <c>EseguiCalcoloTool</c> (Istruttoria.Tools, ora un guscio che chiama qui) —
/// stessa logica, nessun comportamento cambiato. La decisione se includere <c>Passaggi</c> nel JSON
/// (<c>calcoli[].mostra_passaggi</c>) resta nel tool: è una scelta di presentazione, non di calcolo — il
/// calcolo gira comunque identico, il passo restituisce sempre tutti i passaggi.
/// </summary>
public sealed class PassoCalcoli
{
    /// <param name="Calcolo">Il risultato del calcolo (esistente, invariato): uscite, passaggi, motivo se indeterminato.</param>
    /// <param name="ValoriPerCampo">Per ogni nome di campo, i documenti che lo hanno fornito — l'origine di un passaggio di ingresso del calcolo (un passaggio calcolato, senza campo con quel nome nella pratica, non compare qui: il chiamante lo mostra come "calcolato").</param>
    public sealed record Risultato(RisultatoCalcolo Calcolo, IReadOnlyDictionary<string, IReadOnlyList<ValoreDocumento>> ValoriPerCampo);

    /// <summary>Ingresso: l'id del calcolo dichiarato in <c>calcoli[].id</c>, la pratica, la definizione attiva e i calcolatori C# indicizzati per <c>calcoli[].riferimento</c> (iniettati dall'host).</summary>
    public Risultato Esegui(string calcoloId, PraticaGenerica pratica, DefinizioneFascicolo definizione, IReadOnlyDictionary<string, ICalcoloDominio> calcolatori)
    {
        var runner = new CalcoloRunner(definizione, calcolatori);
        var valori = ConsolidamentoPratica.ValoriDecimaliConsolidati(pratica, definizione);
        var risultato = runner.Esegui(calcoloId, valori, pratica.Variante);
        var valoriPerCampo = ConsolidamentoPratica.ValoriPerCampo(pratica, definizione);
        return new Risultato(risultato, valoriPerCampo);
    }
}
