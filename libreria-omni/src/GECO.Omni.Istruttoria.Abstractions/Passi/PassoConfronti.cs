namespace GECO.Omni.Istruttoria;

/// <summary>
/// F2.3 (22/09): servizio di passo tipizzato — esegue tutti i <c>confronti[]</c> della definizione
/// attiva sulla pratica corrente (i 4 tipi: tolleranza/uguaglianza/espressione/presenza), la marcatura
/// "campo critico senza corroborazione" (fonte unica), i disaccordi su campi multi-documento non
/// coperti da un confronto dichiarato (Punto 0), e i campi obbligatori mai arrivati popolati (Punto 1
/// passo B). Adattatore sottile su <see cref="ConfrontoEngine"/> e <see cref="ConsolidamentoPratica"/>
/// (entrambi Istruttoria.Abstractions, motori puri): estratto da <c>ValutaConfrontiTool</c>
/// (Istruttoria.Tools, ora un guscio che chiama qui) — stessa logica, nessun comportamento cambiato.
/// </summary>
public sealed class PassoConfronti
{
    /// <summary>
    /// Esiti aggregati del passo — gli stessi 5 gruppi che <c>ValutaConfrontiTool</c> componeva inline
    /// nel proprio JSON: <paramref name="Esiti"/> (uno per <c>confronti[]</c> dichiarato),
    /// <paramref name="CampoCriticoSenzaCorroborazione"/>/<paramref name="CampiFonteUnica"/> (un booleano
    /// e l'elenco — mai il solo booleano: un campo critico a fonte unica può essere diverso da quello che
    /// un revisore sta osservando), <paramref name="DisaccordiBloccanti"/>/<paramref name="DisaccordiInformativi"/>
    /// (Punto 0: stessa gravità grezza, mai instradata qui — lo smistamento verso Blocca/Segnala/Informa
    /// resta responsabilità di chi chiama, stesso principio di <paramref name="CampiObbligatoriMancanti"/>),
    /// <paramref name="Bloccante"/> (un confronto violato bloccante, o un disaccordo critico, o un campo
    /// obbligatorio mancante bloccante — la stessa regola di sospensione già in uso).
    /// </summary>
    public sealed record Risultato(
        IReadOnlyList<EsitoConfronto> Esiti,
        bool CampoCriticoSenzaCorroborazione,
        IReadOnlyList<string> CampiFonteUnica,
        IReadOnlyList<ConsolidamentoPratica.DisaccordoCampo> DisaccordiBloccanti,
        IReadOnlyList<ConsolidamentoPratica.DisaccordoCampo> DisaccordiInformativi,
        IReadOnlyList<ConsolidamentoPratica.CampoObbligatorioMancante> CampiObbligatoriMancanti,
        bool Bloccante);

    /// <summary>Ingresso: la pratica, la definizione attiva e la policy cliente risolta (può essere <c>null</c> — vedi <see cref="ConsolidamentoPratica.ContestoEspressioni"/>).</summary>
    public Risultato Esegui(PraticaGenerica pratica, DefinizioneFascicolo definizione, PolicyClienteRisolta? policyCliente)
    {
        var schema = new DefinizioneSchemaProvider(definizione);
        var engine = new ConfrontoEngine(definizione, schema);

        var valoriPerCampo = ConsolidamentoPratica.ValoriPerCampo(pratica, definizione);
        var contesto = ConsolidamentoPratica.ContestoEspressioni(pratica, definizione, policyCliente);
        var documentiPresenti = pratica.Documenti.Select(d => d.TipoDocumentoId).ToList();

        var esiti = engine.Valuta(valoriPerCampo, contesto, documentiPresenti);
        var campiFonteUnica = ConsolidamentoPratica.CampiCriticiSenzaCorroborazione(pratica, definizione);
        var bloccanteConfronti = esiti.Any(e => e.Esito == "violato" && SospensionePipeline.DaGravita(e.Gravita));

        var disaccordi = ConsolidamentoPratica.RilevaDisaccordi(pratica, definizione);
        var disaccordiBloccanti = disaccordi.Where(d => d.Critico).ToList();
        var disaccordiInformativi = disaccordi.Where(d => !d.Critico).ToList();
        var disaccordoCritico = disaccordiBloccanti.Count > 0;

        var campiObbligatoriMancanti = ConsolidamentoPratica.CampiObbligatoriMancanti(pratica, definizione);
        var campoObbligatorioMancanteBloccante = campiObbligatoriMancanti.Any(m => SospensionePipeline.DaGravita(m.Gravita));

        return new Risultato(
            esiti, campiFonteUnica.Count > 0, campiFonteUnica,
            disaccordiBloccanti, disaccordiInformativi, campiObbligatoriMancanti,
            bloccanteConfronti || disaccordoCritico || campoObbligatorioMancanteBloccante);
    }
}
