using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using GECO.Omni.Abstractions;
using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Core;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Definizioni;
using GECO.Omni.Istruttoria.Core.Motori;
using GECO.Omni.Istruttoria.Core.Orchestrazione;
using GECO.Omni.Istruttoria.Tools;
using GECO.Omni.Judge;
using GECO.Omni.Tools.Hil;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<DemoOptions>(builder.Configuration.GetSection("GECOOmniDemo"));
builder.Services.AddSingleton<UploadSessionStore>();

var app = builder.Build();

var repoRoot = DemoRuntime.TrovaRepoRoot();
var demoOptions = app.Services.GetRequiredService<IOptions<DemoOptions>>().Value;

// Tappa 0 — stesso formato di V2 (Istruttoria.Core/Definizioni/DefinizioneValidator.cs),
// riusato qui per rifiutare un id malformato PRIMA di comporre un percorso su disco (POST /api/definizioni/salva).
var idDefinizioneComponibileRegex = new Regex(@"^[a-z0-9-]{2,40}$", RegexOptions.Compiled);

// P0: il banner di onestà H3 è letto da un
// responsabile compliance/DPO — una dichiarazione falsa su dove vanno i dati non deve poter tornare
// silenziosamente. Confronto strutturato contro il provider **effettivamente configurato**
// (GECOOmniDemo:Llm:Provider, quello che Demo/DemoRuntime.cs registra davvero) — mai un pattern-match
// su testo libero: una frase onesta come "nessun accordo Azure OpenAI" contiene la parola "Azure"
// proprio per negarlo, e un controllo per sottostringa la scambierebbe per un'affermazione (bug
// trovato e corretto scrivendo questa stessa verifica). Se il banner dichiara un provider diverso da
// quello configurato, l'app non parte.
if (demoOptions.Onesta.ProviderReale != demoOptions.Llm.Provider)
{
    throw new InvalidOperationException(
        $"Configurazione incoerente: GECOOmniDemo:Onesta:ProviderReale ('{demoOptions.Onesta.ProviderReale}') " +
        $"non corrisponde a GECOOmniDemo:Llm:Provider ('{demoOptions.Llm.Provider}'), il provider che " +
        "Demo/DemoRuntime.cs registra davvero. Il banner di onestà (spec H3) non può dichiarare un provider " +
        "diverso da quello realmente in uso. Allinea i due valori nella configurazione.");
}

var uploadStore = app.Services.GetRequiredService<UploadSessionStore>();
var definizioneStore = new FileSystemDefinizioneStore(
    Path.Combine(repoRoot, demoOptions.PercorsoDefinizioni), repoRoot, Path.Combine(repoRoot, demoOptions.PercorsoCatalogo),
    Path.Combine(repoRoot, demoOptions.PercorsoPolicy));
var statoDefinizione = new DefinizioneAttivaState(demoOptions.DefinizioneIdPredefinita);
var catalogoPerDefinizione = new Dictionary<string, EsempiCatalogo>();

// P1: la chiave del provider LLM configurato in
// GECOOmniDemo:Llm:Provider — mai in un appsettings.json tracciato da git, sempre da user-secrets
// (dotnet user-secrets set "GECOOmni:Providers:Llm:ApiKey" "...") o dalla variabile d'ambiente.
var apiKey = app.Configuration["GECOOmni:Providers:Llm:ApiKey"]
    ?? Environment.GetEnvironmentVariable("LLM_API_KEY")
    ?? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY")
    ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY");

async Task<DefinizioneFascicolo> DefinizioneAttivaAsync(CancellationToken ct)
{
    var definizione = await DefinizioneRisoltaAsync(statoDefinizione.Id, ct);
    return definizione ?? throw new InvalidOperationException($"Definizione attiva '{statoDefinizione.Id}' non trovata o non valida.");
}

/// <summary>
/// Risolve una definizione per id, dando **sempre priorità a un override di sessione** (spec Fase 7:
/// "cambiare una tolleranza, applicare, rieseguire e vedere l'esito cambiare") su quella cachata da
/// <see cref="FileSystemDefinizioneStore"/> — quest'ultimo non ricarica mai un file già letto una volta
/// (pigro e cachato per l'intero processo, spec §2.1), quindi un YAML di sessione con lo **stesso id**
/// di una definizione su disco (es. una <c>cqs</c> modificata dal pannello) andrebbe altrimenti sempre
/// perso a favore della versione originale su disco.
/// </summary>
async Task<DefinizioneFascicolo?> DefinizioneRisoltaAsync(string id, CancellationToken ct) =>
    statoDefinizione.DefinizioneDiSessione(id) ?? await definizioneStore.OttieniAsync(id, ct);

// Attendibilita non è mai null dopo il caricamento (DefinizioneLoader.Mappa la costruisce con 'bozza'
// di default) — il parametro nullable qui copre solo un DefinizioneFascicolo costruito a mano nei test.
object AttendibilitaDto(Attendibilita? a) => a is null
    ? new { livello = LivelloAttendibilitaValori.Bozza, fonti = Array.Empty<string>(), note = (string?)null }
    : new { livello = a.Livello, fonti = a.Fonti, note = a.Note };

EsempiCatalogo CatalogoPer(DefinizioneFascicolo definizione)
{
    if (catalogoPerDefinizione.TryGetValue(definizione.Id, out var esistente))
        return esistente;

    var percorso = demoOptions.PercorsoEsempiPerDefinizione.GetValueOrDefault(definizione.Id, $"data/definizioni/esempi/{definizione.Id}");
    var mappaVarianti = new Dictionary<string, string> { ["pensionato"] = "pensionato-inps", ["statale"] = "dipendente-pubblico", ["privato"] = "dipendente-privato" };
    var catalogo = new EsempiCatalogo(definizione, percorso, repoRoot, mappaVarianti);
    catalogoPerDefinizione[definizione.Id] = catalogo;
    return catalogo;
}

app.UseDefaultFiles();
app.UseStaticFiles();

// GET /api/config — branding + definizione attiva + pipeline (spec §4.5 U1/U2/U4) + banner H3 (predisposto, mostrato in Fase 9).
app.MapGet("/api/config", async (CancellationToken ct) =>
{
    var definizione = await DefinizioneAttivaAsync(ct);
    return Results.Ok(new
    {
        productName = demoOptions.Branding.ProductName,
        productTagline = demoOptions.Branding.ProductTagline,
        definizione = new { id = definizione.Id, nome = definizione.Nome, descrizione = definizione.Descrizione },
        varianti = definizione.Varianti.Select(v => new { value = v.Id, label = v.Nome, predefinita = v.Predefinita }),
        pipeline = definizione.Pipeline.Select(p => new { id = p.Id, nome = p.Nome, nota = p.Nota }),
        // Nessun riferimento al modello LLM in uso: il banner resta sul dove (regione/zero-retention),
        // non sul quale modello — su richiesta esplicita, il demo non deve esporre il dettaglio tecnico
        // del provider a chi lo guarda.
        banner = new { regione = demoOptions.Onesta.Regione, zeroRetention = demoOptions.Onesta.ZeroRetention },
        attendibilita = AttendibilitaDto(definizione.Attendibilita),
    });
});

// GET /api/definizioni — elenco delle definizioni disponibili in data/definizioni/prodotti/ (spec §5),
// esteso in Fase B con attendibilita/n_varianti/icona (istruttoria-libreria-prodotti-spec.md §6) — per
// il selettore prodotto (Fase C), che mostra sempre il pallino di attendibilità (regola 2, §4.2).
app.MapGet("/api/definizioni", async (CancellationToken ct) =>
{
    var id = (await definizioneStore.ElencaIdAsync(ct)).Concat(statoDefinizione.IdRegistrati).Distinct();
    var righe = new List<object>();
    foreach (var defId in id)
    {
        var d = await DefinizioneRisoltaAsync(defId, ct);
        if (d is not null)
            righe.Add(new
            {
                id = d.Id, nome = d.Nome, descrizione = d.Descrizione, icona = d.Icona,
                nDocumenti = d.Documenti.Count, nVarianti = d.Varianti.Count, nConfronti = d.Confronti.Count,
                attendibilita = AttendibilitaDto(d.Attendibilita),
            });
    }
    return Results.Ok(righe);
});

// GET /api/definizioni/{id} — sorgente YAML grezzo + riepilogo (spec §5, pannello Fase 7).
app.MapGet("/api/definizioni/{id}", (string id) =>
{
    var percorso = Path.Combine(repoRoot, demoOptions.PercorsoDefinizioni, $"{id}.yaml");
    if (!File.Exists(percorso))
        return Results.NotFound(new { error = $"Definizione '{id}' non trovata." });

    var yaml = File.ReadAllText(percorso);
    var esito = definizioneStore.CaricaTesto(yaml, $"{id}.yaml");
    var d = esito.Definizione;
    return Results.Ok(new
    {
        yaml,
        riepilogo = d is null ? null : new { id = d.Id, nome = d.Nome, descrizione = d.Descrizione, nDocumenti = d.Documenti.Count, nVarianti = d.Varianti.Count, nConfronti = d.Confronti.Count },
    });
});

// POST /api/definizioni/valida — valida un YAML senza attivarlo (spec §5, validazione live Fase 7).
app.MapPost("/api/definizioni/valida", (ValidaDefinizioneRequest body) =>
{
    var esito = definizioneStore.CaricaTesto(body.Yaml, "definizione.yaml");
    var d = esito.Definizione;
    return Results.Ok(new
    {
        valida = esito.Validazione.Valida,
        errori = esito.Validazione.Errori.Select(e => new { riga = e.Riga, colonna = e.Colonna, messaggio = e.Messaggio, regola = e.Regola }),
        riepilogo = d is null ? null : new { id = d.Id, nome = d.Nome, descrizione = d.Descrizione, nDocumenti = d.Documenti.Count, nVarianti = d.Varianti.Count, nConfronti = d.Confronti.Count },
    });
});

// GET /api/catalogo — il catalogo condiviso:
// id, nome, icona, famiglia, campi con nome logico e tipo. Usato dal compositore guidato (Fase E) e,
// in futuro, da un editor del catalogo — se il catalogo non è caricabile, 'documenti' resta vuoto e
// 'validazione' riporta gli errori (V23/V24), mai un 500.
app.MapGet("/api/catalogo", () =>
{
    var catalogo = definizioneStore.CatalogoCorrente();
    return Results.Ok(new
    {
        documenti = (catalogo?.Documenti ?? []).Select(d => new
        {
            id = d.Id,
            nome = d.Nome,
            icona = d.Icona,
            famiglia = d.Famiglia,
            campi = d.Campi.Select(c => new { nome = c.Nome, tipo = c.Tipo, periodo = c.Periodo, critico = c.Critico }),
        }),
        validazione = new
        {
            valida = definizioneStore.ValidazioneCatalogo.Valida,
            errori = definizioneStore.ValidazioneCatalogo.Errori.Select(e => new { riga = e.Riga, colonna = e.Colonna, messaggio = e.Messaggio, regola = e.Regola }),
        },
    });
});

// POST /api/definizioni/proponi-confronti — passo 4 del compositore guidato (spec §5.2, l'algoritmo che
// "vale tutta la funzionalità"): dati gli id documento selezionati ai passi precedenti, propone i
// confronti incrociati plausibili. Body {documentiIds: [...]}.
app.MapPost("/api/definizioni/proponi-confronti", (ProponiConfrontiRequest body) =>
{
    var catalogo = definizioneStore.CatalogoCorrente();
    var documenti = (body.DocumentiIds ?? [])
        .Select(id => catalogo?.Documenti.FirstOrDefault(d => d.Id == id))
        .Where(d => d is not null)
        .Select(d => d!)
        .ToList();
    var proposte = ProponiConfrontiService.Proponi(documenti);
    return Results.Ok(proposte.Select(p => new
    {
        nomeCampo = p.NomeCampo,
        documenti = p.DocumentiCoinvolti,
        tipo = p.Tipo,
        tolleranzaRelativa = p.TolleranzaRelativa,
        normalizza = p.Normalizza,
        critico = p.Critico,
        precompilato = p.Precompilato,
    }));
});

// POST /api/definizioni/componi — genera il YAML dai passi 1-4 del compositore e lo valida (vincolo C1,
// spec §5.3: nessun secondo percorso di codice, passa dallo stesso loader/validatore di ogni altra
// definizione). Non scrive su disco — solo POST /salva lo fa, e solo se valido.
app.MapPost("/api/definizioni/componi", (RichiestaComposizioneDto body) =>
{
    var richiesta = new RichiestaComposizione(
        body.Id, body.Nome, body.Descrizione, body.Icona,
        (body.Varianti ?? []).Select(v => new VarianteComposta(v.Id, v.Nome, v.Predefinita)).ToList(),
        (body.Documenti ?? []).Select(d => new DocumentoComposto(d.Id, d.Applicabilita, d.Varianti)).ToList(),
        (body.Confronti ?? []).Select(c => new ConfrontoConfermato(c.NomeCampo, c.Documenti, c.Tipo, c.TolleranzaRelativa, c.Normalizza)).ToList());

    var yaml = CompositoreYaml.Genera(richiesta, definizioneStore.CatalogoCorrente());
    var esito = definizioneStore.CaricaTesto(yaml, $"{body.Id}.yaml");
    return Results.Ok(new
    {
        yaml,
        valida = esito.Validazione.Valida,
        errori = esito.Validazione.Errori.Select(e => new { riga = e.Riga, colonna = e.Colonna, messaggio = e.Messaggio, regola = e.Regola }),
    });
});

// POST /api/definizioni/salva — scrive un prodotto composto in data/definizioni/prodotti/. Rifiuta se
// non valido (spec §6): il compositore non può mai produrre un file rotto su disco.
//
// Tappa 0: prima di questo fix, `body.Id` non era validato e finiva
// verbatim in un Path.Combine seguito da File.WriteAllText — un id come "../../../Windows/win.ini"
// scriveva fuori dalla cartella prevista — e l'endpoint non richiedeva alcuna autenticazione. Doppia
// barriera: whitelist sul formato dell'id (stesso pattern di V2, applicato PRIMA di comporre il
// percorso) + verifica che il percorso risolto (Path.GetFullPath) resti dentro la cartella delle
// definizioni (stesso principio di WikiPathHelper.GuardPathTraversal, Memory.Wiki.Storage.FileSystem)
// — non ci si fida di una sola delle due. Fail-closed sulla chiave admin: nessuna chiave configurata
// rifiuta sempre, non lascia passare per assenza di configurazione.
app.MapPost("/api/definizioni/salva", (SalvaDefinizioneRequest body, HttpRequest request) =>
{
    if (string.IsNullOrEmpty(demoOptions.AdminApiKey) ||
        request.Headers["X-Admin-Key"].ToString() != demoOptions.AdminApiKey)
        return Results.Unauthorized();

    if (!idDefinizioneComponibileRegex.IsMatch(body.Id))
        return Results.BadRequest(new { error = $"Id '{body.Id}' non valido: deve rispettare il formato '^[a-z0-9-]{{2,40}}$'." });

    var cartellaDefinizioni = Path.GetFullPath(Path.Combine(repoRoot, demoOptions.PercorsoDefinizioni));
    var percorso = Path.GetFullPath(Path.Combine(cartellaDefinizioni, $"{body.Id}.yaml"));
    if (!percorso.StartsWith(cartellaDefinizioni + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new { error = $"Id '{body.Id}' non valido: il percorso risolto esce dalla cartella delle definizioni." });

    var esito = definizioneStore.CaricaTesto(body.Yaml, $"{body.Id}.yaml");
    if (!esito.Validazione.Valida)
        return Results.BadRequest(new { error = "La definizione non è valida, non è stata salvata.", errori = esito.Validazione.Errori });

    File.WriteAllText(percorso, body.Yaml);

    // Registrato di sessione (non attivato) — visibile subito nel selettore (GET /api/definizioni) senza
    // attendere un riavvio del processo, che è l'unico modo in cui FileSystemDefinizioneStore vedrebbe
    // il nuovo file (cache per l'intera vita del processo, spec §2.1).
    statoDefinizione.RegistraDiSessione(esito.Definizione!);
    return Results.Ok(new { ok = true, id = body.Id });
});

// POST /api/definizioni/attiva — cambia la definizione attiva per l'intero processo demo (nessuna
// autenticazione/multi-utente, spec §8 fuori scope): {id} da data/definizioni/prodotti/, oppure {yaml}
// per una definizione di sessione (non persistita su disco).
app.MapPost("/api/definizioni/attiva", async (AttivaDefinizioneRequest body, CancellationToken ct) =>
{
    if (body.Yaml is { Length: > 0 } yaml)
    {
        var esito = definizioneStore.CaricaTesto(yaml, "sessione.yaml");
        if (!esito.Validazione.Valida || esito.Definizione is null)
            return Results.BadRequest(new { error = "La definizione non è valida.", errori = esito.Validazione.Errori });

        statoDefinizione.AttivaDiSessione(esito.Definizione);
        catalogoPerDefinizione.Remove(esito.Definizione.Id);
        return Results.Ok(new { ok = true, id = esito.Definizione.Id });
    }

    if (body.Id is { Length: > 0 } id)
    {
        var definizione = await definizioneStore.OttieniAsync(id, ct);
        if (definizione is null)
            return Results.NotFound(new { error = $"Definizione '{id}' non trovata." });

        statoDefinizione.Attiva(id);
        return Results.Ok(new { ok = true, id });
    }

    return Results.BadRequest(new { error = "Specificare 'id' oppure 'yaml'." });
});

// GET /api/tipi-documento — i documenti della definizione attiva, per il menu di correzione manuale in anteprima.
app.MapGet("/api/tipi-documento", async (CancellationToken ct) =>
{
    var definizione = await DefinizioneAttivaAsync(ct);
    return Results.Ok(definizione.Documenti
        .Select(d => new { value = d.Id, label = d.Nome })
        .OrderBy(t => t.label, StringComparer.CurrentCultureIgnoreCase));
});

// POST /api/upload — caricamento libero: riceve i file di una cartella trascinata, li classifica
// secondo la definizione attiva, deduce la variante e crea una sessione di caricamento con l'anteprima.
app.MapPost("/api/upload", async (HttpRequest request, CancellationToken ct) =>
{
    if (!request.HasFormContentType)
        return Results.BadRequest(new { error = "Richiesta non multipart: carica i file come form-data." });

    var form = await request.ReadFormAsync(ct);
    if (form.Files.Count == 0)
        return Results.BadRequest(new { error = "Nessun file ricevuto." });

    var avvisi = new List<string>();
    var accettati = new List<IFormFile>();
    foreach (var file in form.Files)
    {
        var nome = Path.GetFileName(file.FileName);
        if (UploadFiltro.EDaIgnorareInSilenzio(nome))
            continue;
        if (!UploadFiltro.FormatoSupportato(nome))
        {
            avvisi.Add($"{nome}: formato non supportato, scartato.");
            continue;
        }
        accettati.Add(file);
    }

    if (accettati.Count == 0)
        return Results.BadRequest(new { error = "Nessun documento riconoscibile nella cartella caricata (formati accettati: PDF, DOCX, TXT, MD, HTML, JPG, PNG, WEBP).", avvisi });
    if (accettati.Count > UploadFiltro.MaxFile)
        return Results.BadRequest(new { error = $"Troppi file in una volta sola (massimo {UploadFiltro.MaxFile})." });

    var letti = new List<(string NomeFile, string Formato, byte[] Bytes)>();
    long totaleByte = 0;
    foreach (var file in accettati)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        var nome = Path.GetFileName(file.FileName);

        if (bytes.Length == 0) { avvisi.Add($"{nome}: file vuoto, scartato."); continue; }
        if (bytes.Length > UploadFiltro.MaxDimensioneFileByte) { avvisi.Add($"{nome}: troppo grande, scartato."); continue; }

        totaleByte += bytes.Length;
        letti.Add((nome, Path.GetExtension(nome).TrimStart('.').ToLowerInvariant(), bytes));
    }

    if (totaleByte > UploadFiltro.MaxDimensioneTotaleByte)
        return Results.BadRequest(new { error = "Dimensione totale del caricamento troppo grande." });
    if (letti.Count == 0)
        return Results.BadRequest(new { error = "Nessun documento valido dopo i controlli.", avvisi });

    var definizione = await DefinizioneAttivaAsync(ct);
    await using var documentServices = DemoRuntime.BuildDocumentServices(demoOptions, apiKey ?? "", definizione);
    var classifier = documentServices.GetRequiredService<IDefinizioneDocumentTypeClassifier>();
    var varianteInferenza = new DefinizioneVarianteInferenza(definizione);
    var sessione = await AnteprimaCaricamento.CreaSessioneAsync(definizione.Id, letti, classifier, varianteInferenza, uploadStore, varianteNota: null, ct);

    return Results.Ok(AnteprimaCaricamento.AnteprimaDa(definizione, sessione, avvisi));
});

// GET /api/esempi — la galleria guidata della definizione attiva.
app.MapGet("/api/esempi", async (CancellationToken ct) =>
{
    var definizione = await DefinizioneAttivaAsync(ct);
    var catalogo = CatalogoPer(definizione);
    return Results.Ok(catalogo.Ottieni().Select(c => new
    {
        id = c.Id,
        titolo = c.Titolo,
        descrizione = c.Descrizione,
        esitoAtteso = c.EsitoAtteso is null ? null : new { tipo = c.EsitoAtteso.Tipo, nodo = c.EsitoAtteso.Nodo, contiene = c.EsitoAtteso.Contiene },
        fascicoli = c.Fascicoli.Select(f => new
        {
            id = f.Id,
            titolare = f.Titolare,
            variante = definizione.Varianti.FirstOrDefault(v => v.Id == f.Variante)?.Nome ?? f.Variante,
            documenti = f.Documenti.Count,
        }),
    }));
});

// POST /api/esempi/{casoId}/{fascicoloId} — carica un fascicolo reale del corpus da disco, come POST /api/upload.
app.MapPost("/api/esempi/{casoId}/{fascicoloId}", async (string casoId, string fascicoloId, CancellationToken ct) =>
{
    var definizione = await DefinizioneAttivaAsync(ct);
    var catalogo = CatalogoPer(definizione);
    var fascicolo = catalogo.Trova(casoId, fascicoloId);
    if (fascicolo is null)
        return Results.NotFound(new { error = "Fascicolo d'esempio non trovato." });

    var letti = new List<(string NomeFile, string Formato, byte[] Bytes)>();
    foreach (var doc in fascicolo.Documenti)
        letti.Add((doc.NomeFile, doc.FormatoSorgente, await File.ReadAllBytesAsync(doc.PercorsoAssoluto, ct)));

    await using var documentServices = DemoRuntime.BuildDocumentServices(demoOptions, apiKey ?? "", definizione);
    var classifier = documentServices.GetRequiredService<IDefinizioneDocumentTypeClassifier>();
    var varianteInferenza = new DefinizioneVarianteInferenza(definizione);
    var sessione = await AnteprimaCaricamento.CreaSessioneAsync(definizione.Id, letti, classifier, varianteInferenza, uploadStore, fascicolo.Variante, ct, fascicolo.DataIstruttoria);

    return Results.Ok(AnteprimaCaricamento.AnteprimaDa(definizione, sessione, avvisi: []));
});

// POST /api/upload/{uploadId}/conferma — correzioni manuali dall'anteprima prima di "Esegui".
app.MapPost("/api/upload/{uploadId}/conferma", (string uploadId, ConfermaCaricamentoRequest body) =>
{
    var sessione = uploadStore.Trova(uploadId);
    if (sessione is null)
        return Results.NotFound(new { error = "Sessione di caricamento scaduta o inesistente. Ricarica i file." });

    if (body.Variante is { Length: > 0 } variante)
        sessione.Variante = variante;

    if (body.Documenti is not null)
    {
        var mantenuti = new List<UploadedDocument>();
        foreach (var voce in body.Documenti)
        {
            var doc = sessione.Documenti.FirstOrDefault(d => d.Id == voce.Id);
            if (doc is null || string.IsNullOrWhiteSpace(voce.Tipo))
                continue;
            doc.DocumentoDefinitoId = voce.Tipo;
            mantenuti.Add(doc);
        }
        sessione.Documenti.Clear();
        sessione.Documenti.AddRange(mantenuti);
    }

    return Results.Ok(new { ok = true, documentiRimasti = sessione.Documenti.Count });
});

// GET /api/upload/{uploadId}/file/{docId} — bytes grezzi del documento caricato.
app.MapGet("/api/upload/{uploadId}/file/{docId}", (string uploadId, string docId) =>
{
    var sessione = uploadStore.Trova(uploadId);
    var doc = sessione?.Documenti.FirstOrDefault(d => d.Id == docId);
    return doc is null ? Results.NotFound() : Results.File(doc.Contenuto, UploadFiltro.ContentTypeDa(doc.FormatoSorgente));
});

// GET /api/istruisci?upload={uploadId} — Server-Sent Events: fa girare il motore generico reale.
app.MapGet("/api/istruisci", async (string upload, CancellationToken ct) =>
{
    var sessione = uploadStore.Trova(upload);
    if (sessione is null)
        return Results.NotFound(new { error = "Sessione di caricamento scaduta o inesistente. Ricarica i file." });

    var definizione = await DefinizioneRisoltaAsync(sessione.DefinizioneId, ct);
    if (definizione is null)
        return Results.NotFound(new { error = $"Definizione '{sessione.DefinizioneId}' non più disponibile." });

    // Punto Policy Cliente: risolta
    // sempre dal disco (definizioneStore), anche quando 'definizione' sopra viene da un override di
    // sessione (pannello definizione) — DefinizioneAttivaState non tiene una policy associata
    // all'override, solo il YAML. Caso raro (editing interattivo + policy cliente sullo stesso id) e
    // non peggiorativo: la policy usata è comunque quella reale su disco per questo prodotto, mai una
    // policy inventata o di un prodotto diverso.
    var policyCliente = await definizioneStore.PolicyClienteAsync(definizione.Id, ct);

    return TypedResults.ServerSentEvents(DemoStream.EseguiAsync(sessione, definizione, policyCliente, demoOptions, apiKey, repoRoot, ct));
});

app.Run();

/// <summary>Stato della definizione attiva del processo — nessuna autenticazione/sessione multi-utente (fuori scope, spec §8), quindi una selezione globale è accettabile per la demo.</summary>
internal sealed class DefinizioneAttivaState(string idIniziale)
{
    private readonly Dictionary<string, DefinizioneFascicolo> _sessione = new();

    public string Id { get; private set; } = idIniziale;

    /// <summary>Gli id registrati di sessione (via YAML panel o compositore, Fase E) — usati da GET /api/definizioni per elencarli anche prima di un riavvio del processo, che li renderebbe visibili anche a <see cref="FileSystemDefinizioneStore"/>.</summary>
    public IReadOnlyCollection<string> IdRegistrati => _sessione.Keys;

    public void Attiva(string id) => Id = id;

    /// <summary>Registra una definizione di sessione senza attivarla — usata dal compositore (POST /salva) perché "salvare" non deve cambiare il prodotto attivo sotto l'utente (spec §5.2: si sceglie dal selettore in un passo separato).</summary>
    public void RegistraDiSessione(DefinizioneFascicolo definizione) => _sessione[definizione.Id] = definizione;

    public void AttivaDiSessione(DefinizioneFascicolo definizione)
    {
        RegistraDiSessione(definizione);
        Id = definizione.Id;
    }

    public DefinizioneFascicolo? DefinizioneDiSessione(string id) => _sessione.GetValueOrDefault(id);
}

internal sealed record ValidaDefinizioneRequest(string Yaml);
internal sealed record AttivaDefinizioneRequest(string? Id, string? Yaml);
internal sealed record ProponiConfrontiRequest(List<string>? DocumentiIds);
internal sealed record VarianteCompostaDto(string Id, string Nome, bool Predefinita);
internal sealed record DocumentoCompostoDto(string Id, string Applicabilita, List<string>? Varianti);
internal sealed record ConfrontoConfermatoDto(string NomeCampo, List<string> Documenti, string Tipo, double? TolleranzaRelativa, List<string>? Normalizza);
internal sealed record RichiestaComposizioneDto(
    string Id, string Nome, string Descrizione, string Icona,
    List<VarianteCompostaDto>? Varianti, List<DocumentoCompostoDto>? Documenti, List<ConfrontoConfermatoDto>? Confronti);
internal sealed record SalvaDefinizioneRequest(string Id, string Yaml);
internal sealed record ConfermaCaricamentoRequest(string? Variante, List<ConfermaDocumentoRequest>? Documenti);
internal sealed record ConfermaDocumentoRequest(string Id, string Tipo);

/// <summary>Filtri, limiti e piccole mappature usati solo da <c>POST /api/upload</c> e dagli endpoint collegati — identico a <c>UploadFiltro</c> (App.CqsDemoWeb), nessuna logica specifica al dominio CQS.</summary>
internal static class UploadFiltro
{
    public const int MaxFile = 60;
    public const long MaxDimensioneFileByte = 20 * 1024 * 1024;
    public const long MaxDimensioneTotaleByte = 80 * 1024 * 1024;

    private static readonly HashSet<string> EstensioniAccettate = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".docx", ".txt", ".md", ".html", ".htm", ".jpg", ".jpeg", ".png", ".webp",
    };

    private static readonly HashSet<string> NomiRumoreEsatti = new(StringComparer.OrdinalIgnoreCase)
    {
        "thumbs.db", "desktop.ini",
    };

    public static bool EDaIgnorareInSilenzio(string nomeFile) =>
        nomeFile.StartsWith('.') || NomiRumoreEsatti.Contains(nomeFile)
        || string.Equals(Path.GetExtension(nomeFile), ".json", StringComparison.OrdinalIgnoreCase);

    public static bool FormatoSupportato(string nomeFile) => EstensioniAccettate.Contains(Path.GetExtension(nomeFile));

    public static string ContentTypeDa(string formatoSorgente) => formatoSorgente.ToLowerInvariant() switch
    {
        "jpg" or "jpeg" => "image/jpeg",
        "png" => "image/png",
        "webp" => "image/webp",
        "html" or "htm" => "text/html",
        "txt" => "text/plain",
        "md" => "text/markdown",
        "docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        _ => "application/pdf",
    };

    /// <summary>
    /// F2.9 (`07-roadmap-work-package.md`): genera un id opaco, **non** dal nome del file — prima di
    /// questo WP l'id era lo stem del nome file (es. "obis-m"), plausibile allo stesso modo per
    /// documenti di pratiche diverse (due candidati che caricano entrambi "ObisM.pdf"): non una
    /// collisione nella STESSA pratica (una sola volta per upload, l'incremento numerico la evitava già),
    /// ma un id predicibile che, combinato con lo store per (tenant, documento) di prima di F2.9,
    /// permetteva a due pratiche di sovrascriversi il contenuto a vicenda — corretto insieme, vedi
    /// <c>IPraticaGenericaStore</c> (Istruttoria.Abstractions). Il nome file resta disponibile
    /// separatamente (<see cref="UploadedDocument.NomeFile"/>) per la classificazione e la UI — non
    /// sparisce, smette solo di essere anche l'id.
    /// </summary>
    public static string GeneraIdUnivoco(HashSet<string> idGiaUsati)
    {
        string candidato;
        do candidato = "doc-" + Guid.NewGuid().ToString("N")[..10];
        while (!idGiaUsati.Add(candidato));
        return candidato;
    }
}

/// <summary>Orchestrazione dello stream SSE: semina la pratica generica dai file caricati e classificati, poi esegue dal vivo.</summary>
internal static class DemoStream
{
    public static async IAsyncEnumerable<SseItem<string>> EseguiAsync(
        UploadSession sessione, DefinizioneFascicolo definizione, PolicyClienteRisolta? policyCliente, DemoOptions opts, string? apiKey, string repoRoot,
        [EnumeratorCancellation] CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            yield return Evento(new ErrorEvent(
                "Chiave OpenAI non configurata in questo ambiente: l'istruttoria dal vivo richiede una chiave valida.", Retry: false), "notice");
            yield return Fine();
            yield break;
        }

        yield return Evento(new ModeEvent("live"), "mode");

        // F2.11: il motore deterministico (OrchestratoreIstruttoria, F2.5) è il percorso di default —
        // il flusso ad agente resta disponibile da configurazione (periodo di sicurezza, non codice
        // rimosso) finché il nuovo percorso non ha girato abbastanza in produzione.
        var flusso = opts.UsaOrchestratoreDeterministico
            ? EseguiConOrchestratoreAsync(sessione, definizione, policyCliente, opts, apiKey, repoRoot, ct)
            : EseguiDalVivoAsync(sessione, definizione, policyCliente, opts, apiKey, repoRoot, ct);
        await foreach (var item in flusso)
            yield return item;

        yield return Fine();
    }

    /// <summary>
    /// F2.11: pilota <see cref="OrchestratoreIstruttoria"/> invece del flusso ad agente — l'ordine dei
    /// passi lo decide il motore stesso, non un LLM. La classificazione documento-per-contenuto non
    /// serve qui: <see cref="UploadedDocument.DocumentoDefinitoId"/> è già risolta al caricamento
    /// (<c>AnteprimaCaricamento</c>), la stessa scelta già in uso dal flusso ad agente. Eventi SSE
    /// emessi: <c>stage</c> (uno per nodo) e <c>outcome</c> — non ancora <c>doc</c>/<c>checklist</c>/
    /// <c>calcolo</c>/<c>audit</c>/<c>requisiti_assicurativi</c> (dichiarato: quella UI ricca resta sul
    /// flusso ad agente per ora, non è un requisito di questo WP).
    /// </summary>
    private static async IAsyncEnumerable<SseItem<string>> EseguiConOrchestratoreAsync(
        UploadSession sessione, DefinizioneFascicolo definizione, PolicyClienteRisolta? policyCliente, DemoOptions opts, string apiKey, string repoRoot,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var documentiValidi = sessione.Documenti.Where(d => d.DocumentoDefinitoId is not null).ToList();
        if (documentiValidi.Count == 0)
        {
            yield return Evento(new ErrorEvent("Nessun documento con un tipo riconosciuto: assegna un tipo ad almeno un file in anteprima prima di eseguire."), "notice");
            yield break;
        }

        await using var services = DemoRuntime.BuildServices(opts, apiKey, repoRoot, definizione, policyCliente);

        var dataIstruttoria = sessione.DataIstruttoriaDichiarata
            ?? CalcolatoreDataIstruttoria.Adesso(TimeProvider.System, TimeZoneInfo.FindSystemTimeZoneById(opts.FusoOrarioIstruttoria));
        var praticaId = $"upload-{sessione.Id}";

        var documenti = documentiValidi
            .Select(d => new IngressoDocumento(d.DocumentoDefinitoId, d.NomeFile, () => new MemoryStream(d.Contenuto)))
            .ToList();

        var orchestratore = new OrchestratoreIstruttoria(
            services.GetRequiredService<IDefinizioneDocumentExtractor>(),
            classificatore: null, // già risolto al caricamento — stessa scelta del flusso ad agente
            amlScreeningService: services.GetRequiredService<IAmlScreeningGenerico>(),
            judgeService: services.GetRequiredService<IJudgeService>());

        var translator = new OrchestratoreLiveTranslator(definizione);
        IAsyncEnumerator<EventoIstruttoria>? enumeratore = null;
        try
        {
            enumeratore = orchestratore.EseguiAsync(
                definizione, praticaId, opts.TenantId, sessione.Variante, dataIstruttoria,
                documenti, policyCliente, services.GetRequiredService<IReadOnlyDictionary<string, ICalcoloDominio>>(),
                amlClienteId: praticaId, ct).GetAsyncEnumerator(ct);

            while (true)
            {
                bool haSuccessivo;
                Exception? eccezione = null;
                try
                {
                    haSuccessivo = await enumeratore.MoveNextAsync();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    haSuccessivo = false;
                    eccezione = ex;
                }

                if (eccezione is not null)
                {
                    yield return Evento(new ErrorEvent(FriendlyErrors.DaEccezione(eccezione)), "notice");
                    yield break;
                }
                if (!haSuccessivo)
                    yield break;

                foreach (var (type, data) in translator.Traduci(enumeratore.Current))
                    yield return new SseItem<string>(data, type);
            }
        }
        finally
        {
            if (enumeratore is not null)
                await enumeratore.DisposeAsync();
        }
    }

    private static async IAsyncEnumerable<SseItem<string>> EseguiDalVivoAsync(
        UploadSession sessione, DefinizioneFascicolo definizione, PolicyClienteRisolta? policyCliente, DemoOptions opts, string apiKey, string repoRoot,
        [EnumeratorCancellation] CancellationToken ct)
    {
        await using var services = DemoRuntime.BuildServices(opts, apiKey, repoRoot, definizione, policyCliente);
        var praticaStore = services.GetRequiredService<IPraticaGenericaStore>();

        var documenti = sessione.Documenti
            .Where(d => d.DocumentoDefinitoId is not null)
            .Select(d => new DocumentoGenerico(d.Id, d.DocumentoDefinitoId!, d.NomeFile, d.FormatoSorgente, []))
            .ToList();

        if (documenti.Count == 0)
        {
            yield return Evento(new ErrorEvent("Nessun documento con un tipo riconosciuto: assegna un tipo ad almeno un file in anteprima prima di eseguire."), "notice");
            yield break;
        }

        // Punto 2: la galleria dichiara la propria
        // data_istruttoria nel manifest del fascicolo (EsempiCatalogo/UploadSession.DataIstruttoriaDichiarata)
        // — un fascicolo del corpus è statico, deve restare riproducibile a prescindere da quando gira
        // davvero. Solo /api/upload (nessuna dichiarazione possibile) usa l'orologio reale.
        var dataIstruttoria = sessione.DataIstruttoriaDichiarata
            ?? CalcolatoreDataIstruttoria.Adesso(TimeProvider.System, TimeZoneInfo.FindSystemTimeZoneById(opts.FusoOrarioIstruttoria));
        var pratica = new PraticaGenerica($"upload-{sessione.Id}", opts.TenantId, definizione.Id, sessione.Variante, documenti, dataIstruttoria);
        Exception? erroreSeed = null;
        try
        {
            await praticaStore.SaveAsync(pratica, ct);
            foreach (var doc in sessione.Documenti.Where(d => d.DocumentoDefinitoId is not null))
            {
                await using var contenuto = new MemoryStream(doc.Contenuto);
                await praticaStore.SaveDocumentContentAsync(opts.TenantId, pratica.Id, doc.Id, contenuto, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            erroreSeed = ex;
        }

        if (erroreSeed is not null)
        {
            yield return Evento(new ErrorEvent(FriendlyErrors.DaEccezione(erroreSeed)), "notice");
            yield break;
        }

        var factory = services.GetRequiredService<IAgentOrchestratorFactory>();
        var orchestrator = factory.Create(DemoRuntime.AgentProfileName);
        var questionStore = services.GetRequiredService<IAgentQuestionStore>();
        var translator = new LiveTranslatorGenerico(pratica, definizione);

        var elencoDocumenti = string.Join("\n", pratica.Documenti.Select(d => $"- {d.Id}"));
        var elencoCalcoli = definizione.Calcoli.Count == 0
            ? "(nessun calcolo di dominio dichiarato in questa definizione — salta questo passaggio)"
            : string.Join("\n", definizione.Calcoli.Select(c => $"- {c.Id} ({c.Nome})"));
        var prompt =
            $"Istruisci la pratica '{pratica.Id}' (definizione '{definizione.Nome}'). Documenti disponibili " +
            $"(usa esattamente questi ID con estrai_documento, uno per volta):\n{elencoDocumenti}\n\n" +
            $"Calcoli di dominio disponibili (usa esattamente questi ID con esegui_calcolo, uno per volta):\n{elencoCalcoli}\n\n" +
            "Estrai tutti i documenti, valuta i confronti tra documenti, verifica la completezza, esegui " +
            "i calcoli di dominio elencati sopra (se presenti) e prepara il fascicolo. Se tutto è a posto, " +
            "proponi la delibera; altrimenti spiega perché la pratica non può avanzare.";

        var resumeRimanenti = 5;
        string? prossimoToken = null;
        string? domandaPendenteId = null;

        while (true)
        {
            if (prossimoToken is not null && domandaPendenteId is not null)
            {
                await questionStore.SetAnsweredAsync(opts.TenantId, domandaPendenteId, "Sì, approvo. Procedi pure.", "demo-auto", ct);
                domandaPendenteId = null;
            }

            var enumerator = prossimoToken is null
                ? orchestrator.RunStreamingAsync(prompt, ct: ct).GetAsyncEnumerator(ct)
                : orchestrator.ResumeStreamingAsync(prossimoToken, ct: ct).GetAsyncEnumerator(ct);
            prossimoToken = null;
            var richiediRipresa = false;

            try
            {
                while (true)
                {
                    bool haSuccessivo;
                    Exception? eccezione = null;
                    try
                    {
                        haSuccessivo = await enumerator.MoveNextAsync();
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        haSuccessivo = false;
                        eccezione = ex;
                    }

                    if (eccezione is not null)
                    {
                        yield return Evento(new ErrorEvent(FriendlyErrors.DaEccezione(eccezione)), "notice");
                        yield break;
                    }
                    if (!haSuccessivo)
                        yield break;

                    var evt = enumerator.Current;
                    foreach (var (type, data) in translator.Traduci(evt))
                        yield return new SseItem<string>(data, type);

                    if (evt is ToolCallCompleted completatoTool && completatoTool.ToolName == AskUserQuestionTool.Name)
                        domandaPendenteId = EstraiQuestionId(completatoTool.Result.OutputJson);

                    if (evt is RunCompleted)
                    {
                        foreach (var (type, data) in translator.EmettiEsitoFinale())
                            yield return new SseItem<string>(data, type);
                        yield break;
                    }
                    if (evt is RunError)
                        yield break;

                    if (evt is RunSuspended sospeso)
                    {
                        if (translator.EDecisivo() || resumeRimanenti <= 0)
                        {
                            foreach (var (type, data) in translator.EmettiEsitoFinale())
                                yield return new SseItem<string>(data, type);
                            yield break;
                        }

                        resumeRimanenti--;
                        prossimoToken = sospeso.ResumeToken;
                        richiediRipresa = true;
                        break;
                    }
                }
            }
            finally
            {
                await enumerator.DisposeAsync();
            }

            if (!richiediRipresa)
                yield break;
        }
    }

    private static string? EstraiQuestionId(string outputJson)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(outputJson);
            return doc.RootElement.TryGetProperty("question_id", out var id) ? id.GetString() : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static SseItem<string> Evento<T>(T payload, string tipo) => new(SseJson.Write(payload), tipo);

    private static SseItem<string> Fine() => new("{}", "done");
}
