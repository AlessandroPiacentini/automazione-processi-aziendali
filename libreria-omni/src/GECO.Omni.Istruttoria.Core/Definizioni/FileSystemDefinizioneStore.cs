namespace GECO.Omni.Istruttoria.Core.Definizioni;

/// <summary>
/// <see cref="IDefinizioneStore"/> su filesystem: scansiona <c>data/definizioni/prodotti/*.yaml</c>,
/// pigro e cachato (stesso principio di <c>EsempiCatalogo</c> in <c>App.CqsDemoWeb</c> — il corpus di
/// definizioni non cambia mentre il processo gira). L'id di ogni definizione è quello dichiarato nel
/// campo <c>id</c> del YAML; se mancante o non valido, si usa il nome del file come fallback così una
/// definizione malformata resta comunque elencabile (per essere corretta) invece di sparire.
///
/// <para>
/// Carica anche il catalogo condiviso (`docs/plans/istruttoria-libreria-prodotti-spec.md` §2,
/// <paramref name="percorsoCatalogo"/>) una sola volta, e lo passa a ogni definizione durante la
/// scansione perché <c>usa:</c> venga risolto. <paramref name="percorsoCatalogo"/> <c>null</c> o
/// inesistente non è un errore: le definizioni senza voci <c>usa:</c> restano perfettamente utilizzabili.
/// </para>
///
/// <para>
/// Punto Policy Cliente: se
/// <paramref name="percorsoPolicy"/> è dato, per ogni <c>&lt;nomefile&gt;.yaml</c> in
/// <paramref name="cartella"/> si cerca <c>&lt;percorsoPolicy&gt;/&lt;nomefile&gt;.yaml</c> — stessa
/// convenzione già in uso per l'id di fallback (nome file), non un id separato da tenere sincronizzato.
/// Assente per un prodotto → <c>policyCliente: null</c> per quella definizione: nessun errore, a meno
/// che la definizione stessa dichiari un <c>tolleranza_relativa_policy</c> che a quel punto non può
/// risolversi (V37) — lo stesso principio "fallire rumorosamente" del resto di questo meccanismo, mai
/// un valore silenzioso.
/// </para>
/// </summary>
public sealed class FileSystemDefinizioneStore(string cartella, string? radiceRepo = null, string? percorsoCatalogo = null, string? percorsoPolicy = null) : IDefinizioneStore
{
    private readonly DefinizioneLoader _loader = new();
    private readonly CatalogoLoader _catalogoLoader = new();
    private readonly PolicyClienteLoader _policyLoader = new();
    private readonly Lock _lock = new();
    private Dictionary<string, VoceCache>? _cache;
    private RisultatoCatalogo? _catalogo;

    /// <summary>Una definizione caricata insieme alla policy cliente risolta durante lo stesso caricamento — la cache tiene entrambe, non solo la prima, cosí <see cref="PolicyClienteAsync"/> non deve ri-risolvere il file di policy a ogni chiamata (Punto Policy Cliente, Tappa B gruppo 4).</summary>
    private sealed record VoceCache(RisultatoCaricamento Caricamento, PolicyClienteRisolta? Policy);

    /// <summary>L'esito di validazione del catalogo condiviso (V23/V24) — canale separato da ogni singola definizione, spec §A.2 di `istruttoria-libreria-prodotti-spec.md`.</summary>
    public RisultatoValidazione ValidazioneCatalogo => Catalogo().Validazione;

    /// <summary>Il catalogo condiviso risolto — <c>null</c> se non configurato o non caricabile (vedi <see cref="ValidazioneCatalogo"/> per il perché).</summary>
    public Catalogo? CatalogoCorrente() => Catalogo().Catalogo;

    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ElencaIdAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>(Carica().Keys.OrderBy(x => x, StringComparer.Ordinal).ToList());

    /// <inheritdoc />
    public Task<DefinizioneFascicolo?> OttieniAsync(string id, CancellationToken ct = default) =>
        Task.FromResult(Carica().GetValueOrDefault(id)?.Caricamento.Definizione);

    /// <inheritdoc />
    public Task<RisultatoValidazione?> ValidaAsync(string id, CancellationToken ct = default) =>
        Task.FromResult(Carica().TryGetValue(id, out var r) ? r.Caricamento.Validazione : null);

    /// <summary>
    /// Punto Policy Cliente: la
    /// policy cliente risolta per <paramref name="id"/> durante lo stesso caricamento usato da
    /// <see cref="OttieniAsync"/> — mai ri-risolta a parte, così i due restano sempre coerenti fra loro
    /// (nessun rischio di leggere la definizione caricata con una policy e questo metodo con un'altra,
    /// magari più recente sul filesystem). <c>null</c> se il prodotto non ha un file di policy
    /// risolvibile — stesso significato di <c>policyCliente: null</c> in <see cref="DefinizioneLoader.CaricaDaTesto"/>.
    /// </summary>
    public Task<PolicyClienteRisolta?> PolicyClienteAsync(string id, CancellationToken ct = default) =>
        Task.FromResult(Carica().GetValueOrDefault(id)?.Policy);

    /// <summary>
    /// Carica e valida testo YAML di una definizione senza leggerlo da disco — usato dal pannello
    /// definizione e dal compositore guidato (endpoint <c>/valida</c>, <c>/attiva</c>, <c>/componi</c>).
    /// Risolve <c>usa:</c> contro lo stesso catalogo di questo store e passa gli id già caricati (regola
    /// V2) — unico punto che questi endpoint devono chiamare, invece di costruire un
    /// <see cref="DefinizioneLoader"/> spaiato senza contesto. Risolve anche la policy cliente per
    /// <paramref name="nomeFile"/>, stessa convenzione file-per-file di <see cref="Scansiona"/> — un
    /// testo di sessione senza un file di policy corrispondente su disco si comporta come un prodotto
    /// che non ne ha mai avuta una (nessun errore, a meno che il testo stesso referenzi una manopola).
    /// </summary>
    public RisultatoCaricamento CaricaTesto(string yaml, string nomeFile)
    {
        var catalogo = Catalogo().Catalogo;
        var (policyCliente, erroriPolicyFile) = RisolviPolicy(yaml, Path.GetFileNameWithoutExtension(nomeFile), catalogo);
        var esito = _loader.CaricaDaTesto(yaml, nomeFile, Carica().Keys, radiceRepo, catalogo, policyCliente);
        return ConEsitoPolicyFile(esito, erroriPolicyFile);
    }

    /// <summary>
    /// Carica (se esiste) e valida <c>&lt;percorsoPolicy&gt;/&lt;nomeProdotto&gt;.yaml</c> contro
    /// l'unione delle manopole comuni (<see cref="Catalogo.PolicyClienteComune"/>) e di quelle di
    /// prodotto dichiarate nel testo stesso (<see cref="DefinizioneLoader.EstraiManopolePolicyProdotto"/>
    /// — l'unico modo per conoscerle PRIMA di aver completato il caricamento pieno, che è ciò per cui
    /// questo risultato serve). Assenza del file → <c>(null, [])</c>, mai un errore.
    /// </summary>
    private (PolicyClienteRisolta? Policy, IReadOnlyList<ErroreDefinizione> Errori) RisolviPolicy(string testoProdotto, string nomeProdotto, Catalogo? catalogo)
    {
        if (percorsoPolicy is null)
            return (null, []);

        var percorsoFilePolicy = Path.Combine(percorsoPolicy, nomeProdotto + ".yaml");
        if (!File.Exists(percorsoFilePolicy))
            return (null, []);

        var manopoleProdotto = _loader.EstraiManopolePolicyProdotto(testoProdotto);
        var manopoleAmmesse = (catalogo?.PolicyClienteComune ?? []).Concat(manopoleProdotto).ToList();
        var testoPolicy = File.ReadAllText(percorsoFilePolicy);
        var risultato = _policyLoader.CaricaDaTesto(testoPolicy, Path.GetFileName(percorsoFilePolicy), nomeProdotto, manopoleAmmesse);
        return (risultato.Policy, risultato.Validazione.Errori);
    }

    /// <summary>Antepone gli errori del file di policy (se presenti) a quelli della definizione — stesso trattamento di <c>erroriRisoluzione</c>/<c>erroriPolicy</c> dentro <see cref="DefinizioneLoader.CaricaDaTesto"/>, un canale in più che questo store somma prima di restituire.</summary>
    private static RisultatoCaricamento ConEsitoPolicyFile(RisultatoCaricamento esito, IReadOnlyList<ErroreDefinizione> erroriPolicyFile)
    {
        if (erroriPolicyFile.Count == 0)
            return esito;
        return esito with { Validazione = new RisultatoValidazione(false, [.. erroriPolicyFile, .. esito.Validazione.Errori]) };
    }

    private RisultatoCatalogo Catalogo()
    {
        lock (_lock)
            return _catalogo ??= CaricaCatalogo();
    }

    private RisultatoCatalogo CaricaCatalogo()
    {
        if (percorsoCatalogo is null || !File.Exists(percorsoCatalogo))
            return new RisultatoCatalogo(null, RisultatoValidazione.Successo);

        var testo = File.ReadAllText(percorsoCatalogo);
        return _catalogoLoader.CaricaDaTesto(testo, Path.GetFileName(percorsoCatalogo));
    }

    private Dictionary<string, VoceCache> Carica()
    {
        // Il catalogo si risolve fuori dal lock di _cache (mai annidato: Catalogo() prende lo stesso
        // _lock) — sequenziale, non annidato, evita ogni dubbio sulla rientranza di System.Threading.Lock.
        var catalogo = Catalogo().Catalogo;
        lock (_lock)
            return _cache ??= Scansiona(catalogo);
    }

    private Dictionary<string, VoceCache> Scansiona(Catalogo? catalogo)
    {
        var risultati = new Dictionary<string, VoceCache>(StringComparer.Ordinal);
        if (!Directory.Exists(cartella))
            return risultati;

        var idCaricati = new List<string>();
        foreach (var percorso in Directory.GetFiles(cartella, "*.yaml").OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var nomeFile = Path.GetFileName(percorso);
            var nomeProdotto = Path.GetFileNameWithoutExtension(percorso);
            var testo = File.ReadAllText(percorso);
            var (policyCliente, erroriPolicyFile) = RisolviPolicy(testo, nomeProdotto, catalogo);
            var esito = ConEsitoPolicyFile(_loader.CaricaDaTesto(testo, nomeFile, idCaricati, radiceRepo, catalogo, policyCliente), erroriPolicyFile);
            var id = esito.Definizione?.Id is { Length: > 0 } idValido ? idValido : nomeProdotto;
            risultati[id] = new VoceCache(esito, policyCliente);
            idCaricati.Add(id);
        }

        return risultati;
    }
}
