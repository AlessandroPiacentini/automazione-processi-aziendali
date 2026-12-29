namespace GECO.Omni.Istruttoria;

/// <summary>
/// I quattro esiti possibili di un rilievo (confronto, giudice, validatore, campo obbligatorio) una
/// volta classificato per gravità e stato — mai un valore inventato dal chiamante, sempre il risultato
/// di <see cref="InstradamentoEsito.Instrada"/>.
/// </summary>
public enum CanaleEsito
{
    /// <summary>Ferma la pipeline — solo un esito "a stato forte" con gravità bloccante.</summary>
    Blocca,
    /// <summary>Visibile, non blocca — l'esito compare in una lista "Segnalazioni".</summary>
    Segnala,
    /// <summary>Visibile, peso più basso — l'esito compare in una lista "Informazioni".</summary>
    Informa,
    /// <summary>Scompare — l'UNICO modo ammesso in cui un esito può non comparire da nessuna parte.</summary>
    Silenzio,
}

/// <summary>
/// Punto Policy Cliente — punto unico che decide
/// verso quale canale va un rilievo, dato la sua gravità e se lo stato è "forte" (violato / fallito /
/// assente / non-coerente) o "indeterminato" (il presupposto stesso non è accertabile — solo i confronti
/// a espressione hanno oggi questo secondo stato). Trovato duplicato tre volte, in forme diverse, in
/// <c>LiveTranslatorGenerico.cs</c> (confronti "violato", confronti "indeterminato", giudice — tre
/// mappature leggermente diverse, mai un punto solo) prima di questo file — la stessa ricaduta di
/// classe già vista per <c>SospensionePipeline</c> (Domain/, accanto a questo): un produttore in più
/// senza un punto unico prima o poi diverge.
///
/// <para>
/// Vive qui, non nell'host che lo consuma: la mappatura gravità+stato→canale non è presentazione, è
/// COME SI COMPORTA IL PRODOTTO quando una regola bloccante ha un presupposto non accertato — la stessa
/// domanda a cui risponde già <see cref="SospensionePipeline.DaGravita"/>. Un secondo host, un'API
/// cliente, un generatore di report devono raggiungere la stessa risposta senza copiarla. Zero
/// dipendenza da tipi di presentazione (liste UI, JSON di output): prende una gravità e uno stato,
/// restituisce un <see cref="CanaleEsito"/> — il chiamante resta padrone dei propri effetti collaterali
/// (evidenza, causa bloccante, abbassamento di confidenza), la funzione decide SOLO il canale.
/// </para>
///
/// <para>
/// <b>Silenzio è l'UNICO modo ammesso in cui un esito può sparire</b> — nessun produttore può scartare
/// un rilievo se non passando da qui e ricevendo <see cref="CanaleEsito.Silenzio"/> indietro. Verificato
/// da <c>InstradamentoEsitoTests</c> (le 6 combinazioni esaustive) e da un guardiano di allineamento
/// contro <see cref="GravitaValori.Tutte"/> (stesso principio di <c>AllineamentoVocabolariTests</c>).
/// </para>
/// </summary>
public static class InstradamentoEsito
{
    /// <param name="gravita">Uno dei tre valori di <see cref="GravitaValori.Tutte"/> — mai altro, verificato al caricamento dalle regole V del validatore.</param>
    /// <param name="statoForte">
    /// <c>true</c> per uno stato "forte" (violato / fallito / assente / non-coerente): la regola SI
    /// APPLICA e il presupposto è accertato. <c>false</c> per uno stato "indeterminato": non si può
    /// stabilire se la regola sia rispettata — una regola bloccante non può mai bloccare su un
    /// presupposto non accertato, quindi ricade su <see cref="CanaleEsito.Segnala"/> invece che
    /// <see cref="CanaleEsito.Blocca"/>.
    /// </param>
    public static CanaleEsito Instrada(string gravita, bool statoForte) => (gravita, statoForte) switch
    {
        (GravitaValori.Bloccante, true) => CanaleEsito.Blocca,
        (GravitaValori.Attenzione, true) => CanaleEsito.Segnala,
        (GravitaValori.Informativa, true) => CanaleEsito.Informa,

        // Indeterminato: mai un blocco su un presupposto non accertato (bloccante → Segnala, non
        // Blocca); mai silenzio su un obbligo di legge il cui presupposto non si sa stabilire
        // (attenzione → Informa, non Silenzio); silenzio resta ammesso solo dove il prodotto lo ha
        // scelto esplicitamente (informativa → Silenzio, l'unico caso).
        (GravitaValori.Attenzione, false) => CanaleEsito.Informa,
        (GravitaValori.Bloccante, false) => CanaleEsito.Segnala,
        (GravitaValori.Informativa, false) => CanaleEsito.Silenzio,

        _ => throw new InvalidOperationException(
            $"Gravità '{gravita}' non riconosciuta — vocabolario chiuso GravitaValori.Tutte ('{string.Join("', '", GravitaValori.Tutte)}'). " +
            "Mai un canale scelto per default: un valore fuori vocabolario è un errore di caricamento che le regole V avrebbero dovuto impedire prima di qui."),
    };
}
