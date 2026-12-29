namespace GECO.Omni.Istruttoria;

/// <summary>
/// Esegue un calcolo di dominio dichiarato in <c>calcoli[]</c> (spec §3.2/§3.5). Motore
/// <see cref="MotoreCalcoloValori.CSharp"/>: non risolve <c>Riferimento</c> per riflessione a runtime
/// (quello è compito una tantum di V11, a validazione della definizione) — riceve gli
/// <see cref="ICalcoloDominio"/> già risolti dall'host, indicizzati per lo stesso nome usato in
/// <c>calcoli[].riferimento</c>, coerente con la composition root solo in <c>Program.cs</c> (CLAUDE.md
/// radice). Motore <see cref="MotoreCalcoloValori.Espressione"/> (P2,
/// `docs/plans/istruttoria-generica-chiusura-limiti.md`): valuta <c>CalcoloConfig.Espressione</c> con
/// il <c>Valutatore</c> esistente (Espressioni/), zero C# aggiuntivo richiesto per definire un nuovo
/// calcolo — solo YAML.
/// </summary>
public sealed class CalcoloRunner(DefinizioneFascicolo definizione, IReadOnlyDictionary<string, ICalcoloDominio> calcolatori)
{
    /// <summary>
    /// Esegue il calcolo <paramref name="calcoloId"/>. <paramref name="variante"/> è sempre iniettata
    /// nei parametri/contesto come <c>"variante"</c> (oltre a quelli statici di <c>calcoli[].parametri</c>): è
    /// l'unico modo per un calcolo di sapere su quale variante sta operando, dato che
    /// <c>calcoli[].parametri</c> è statico e non può contenere un valore per-esecuzione.
    /// </summary>
    public RisultatoCalcolo Esegui(string calcoloId, IReadOnlyDictionary<string, decimal?> valoriConsolidati, string variante)
    {
        var config = definizione.Calcoli.FirstOrDefault(c => c.Id == calcoloId)
            ?? throw new InvalidOperationException($"Il calcolo '{calcoloId}' non è definito in '{definizione.Id}'.");

        if (config.Motore == MotoreCalcoloValori.Python)
            throw new NotSupportedException($"Il calcolo '{calcoloId}' usa il motore 'python', non ancora supportato (fuori scope, spec §8).");

        if (config.Motore == MotoreCalcoloValori.Espressione)
            return EseguiEspressione(config, valoriConsolidati, variante);

        if (config.Motore != MotoreCalcoloValori.CSharp)
            throw new NotSupportedException($"Motore di calcolo '{config.Motore}' non supportato per il calcolo '{calcoloId}'.");

        if (config.Riferimento is not { Length: > 0 } riferimento || !calcolatori.TryGetValue(riferimento, out var calcolatore))
            throw new InvalidOperationException($"Nessun ICalcoloDominio registrato per '{config.Riferimento}' (calcolo '{calcoloId}').");

        var input = config.Input.ToDictionary(nome => nome, nome => valoriConsolidati.GetValueOrDefault(nome));
        var parametri = new Dictionary<string, object?>(config.Parametri) { ["variante"] = variante };

        return calcolatore.Esegui(input, parametri);
    }

    /// <summary>
    /// Valuta <see cref="CalcoloConfig.Espressione"/> sul contesto consolidato. Esito
    /// <see cref="EsitoCondizione.Indeterminato"/>-equivalente (un campo mancante, una divisione per
    /// zero, un tipo incompatibile) produce <see cref="RisultatoCalcolo.Motivo"/> valorizzato e
    /// <see cref="RisultatoCalcolo.Uscite"/> vuoto — <b>mai zero al posto di indeterminato</b>: un
    /// calcolo che non può essere determinato deve dirlo, non fingere un risultato.
    /// </summary>
    private static RisultatoCalcolo EseguiEspressione(CalcoloConfig config, IReadOnlyDictionary<string, decimal?> valoriConsolidati, string variante)
    {
        if (config.Espressione is not { Length: > 0 } espressione)
            throw new InvalidOperationException($"Il calcolo '{config.Id}' ha motore 'espressione' ma non specifica 'espressione' (V11 avrebbe dovuto respingere questa definizione).");

        var contesto = CostruisciContesto(valoriConsolidati, config.Parametri, variante);

        // D1.3: la cattura dei passaggi è stata estratta in
        // ValutatoreConPassaggi (Espressioni/), riusata anche da ConfrontoEngine per i confronti
        // 'espressione' — prima duplicata solo qui.
        var (risultato, passaggi) = ValutatoreConPassaggi.Valuta(espressione, contesto);

        if (risultato.Tipo != TipoValore.Decimale)
            return new RisultatoCalcolo(new Dictionary<string, decimal>(), [],
                $"Il calcolo '{config.Id}' non è determinabile con i dati disponibili (espressione: '{espressione}').");

        return new RisultatoCalcolo(new Dictionary<string, decimal> { [config.Id] = risultato.Decimale!.Value }, passaggi);
    }

    /// <summary>I valori consolidati della pratica + i parametri statici del calcolo + la variante corrente, tutti come identificatori risolvibili dal <c>Valutatore</c>.</summary>
    private static Dictionary<string, Valore> CostruisciContesto(
        IReadOnlyDictionary<string, decimal?> valoriConsolidati, IReadOnlyDictionary<string, object?> parametri, string variante)
    {
        var contesto = new Dictionary<string, Valore>();
        foreach (var (nome, valore) in valoriConsolidati)
            contesto[nome] = valore is null ? Valore.Indeterminato : Valore.DiDecimale(valore.Value);
        foreach (var (nome, valore) in parametri)
            contesto[nome] = ValoreDi(valore);
        contesto["variante"] = Valore.DiStringa(variante);
        return contesto;
    }

    private static Valore ValoreDi(object? valore) => valore switch
    {
        null => Valore.Indeterminato,
        decimal d => Valore.DiDecimale(d),
        double d => Valore.DiDecimale((decimal)d),
        float f => Valore.DiDecimale((decimal)f),
        int i => Valore.DiDecimale(i),
        long l => Valore.DiDecimale(l),
        bool b => Valore.DiBooleano(b),
        string s => Valore.DiStringa(s),
        _ => Valore.Indeterminato,
    };

}
