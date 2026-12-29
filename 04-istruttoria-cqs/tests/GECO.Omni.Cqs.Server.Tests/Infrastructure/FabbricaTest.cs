using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Omni.Cqs.Server.Tests.Infrastructure;

internal sealed record RispostaAccessoTest([property: JsonPropertyName("access_token")] string AccessToken, [property: JsonPropertyName("tenant_id")] string TenantId);
internal sealed record PraticaTest([property: JsonPropertyName("id")] string Id, [property: JsonPropertyName("stato")] string Stato);
internal sealed record DocumentoCaricatoTest([property: JsonPropertyName("id")] string Id, [property: JsonPropertyName("tipo_documento_id")] string TipoDocumentoId);
internal sealed record EsecuzioneTest([property: JsonPropertyName("esecuzione_id")] string EsecuzioneId);
internal sealed record EvidenzaTest([property: JsonPropertyName("chiave")] string Chiave, [property: JsonPropertyName("valore")] string Valore);

/// <summary>Proiezione piatta sulla busta di esportazione completa (F3.6, docs/api/esito-pratica.v1.schema.json) — stesse 5 proprietà di prima di F3.6, così i test che le usavano non hanno dovuto cambiare, solo il vocabolario di <see cref="Classe"/> (ora "proposta_di_delibera"/"integrazione"/"bloccato", non più "Verde"/"Ambra"/"Rosso").</summary>
internal sealed record EsitoTest(string Classe, string Titolo, string Motivazione, string EsecuzioneId, List<EvidenzaTest>? Evidenza = null);

// DTO di lettura della busta ANNIDATA reale (F3.6) — solo i campi che i test usano oggi, non l'intero schema.
internal sealed record EsecuzioneEsportazioneTest([property: JsonPropertyName("id")] string Id);
internal sealed record CausaTest([property: JsonPropertyName("codice")] string Codice, [property: JsonPropertyName("messaggio")] string Messaggio);
internal sealed record EsitoNestedTest(
    [property: JsonPropertyName("classe")] string Classe,
    [property: JsonPropertyName("titolo")] string Titolo,
    [property: JsonPropertyName("motivazione")] string Motivazione,
    [property: JsonPropertyName("cause")] List<CausaTest> Cause);
internal sealed record EsportazioneEsitoRispostaTest(
    [property: JsonPropertyName("esecuzione")] EsecuzioneEsportazioneTest Esecuzione,
    [property: JsonPropertyName("esito")] EsitoNestedTest Esito);
internal sealed record CorrezioneAccettataTest([property: JsonPropertyName("esecuzione_id")] string EsecuzioneId);
internal sealed record DecisioneTest(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("esecuzione_id")] string EsecuzioneId,
    [property: JsonPropertyName("esito")] string Esito,
    [property: JsonPropertyName("motivazione")] string? Motivazione,
    [property: JsonPropertyName("autore")] string Autore,
    [property: JsonPropertyName("data")] DateTimeOffset Data);
internal sealed record CorrezioneTest(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("documento_id")] string? DocumentoId,
    [property: JsonPropertyName("nome_campo")] string NomeCampo,
    [property: JsonPropertyName("valore_originale")] string? ValoreOriginale,
    [property: JsonPropertyName("valore_corretto")] string ValoreCorretto,
    [property: JsonPropertyName("motivazione")] string Motivazione,
    [property: JsonPropertyName("autore")] string Autore,
    [property: JsonPropertyName("data")] DateTimeOffset Data);

/// <summary>Un documento del fascicolo di test — <see cref="TipoKebab"/> combacia con <c>documenti[].id</c> di <c>cqs.yaml</c> (trasformazione meccanica PascalCase→kebab-case, verificata contro lo YAML reale).</summary>
internal sealed record DocumentoFascicoloTest(string TipoKebab, string NomeFile);

internal sealed record FascicoloTest(string CartellaAssoluta, string Platea, string Variante, DateOnly DataIstruttoria, IReadOnlyList<DocumentoFascicoloTest> Documenti);

/// <summary>Aiuti condivisi dai test — login, creazione pratica, caricamento documenti "da ground truth" (marcatore = cartella), avvio istruttoria, attesa dell'esito.</summary>
internal static class FabbricaTest
{
    private static readonly Dictionary<string, string> MappaVarianti = new()
    {
        ["pensionato"] = "pensionato-inps",
        ["statale"] = "dipendente-pubblico",
        ["privato"] = "dipendente-privato",
    };

    public static FascicoloTest LeggiFascicolo(string repoRoot, string casoId, string fascicoloId)
    {
        var cartella = Path.Combine(repoRoot, "data", "demo_per_caso", casoId, fascicoloId);
        using var documento = JsonDocument.Parse(File.ReadAllText(Path.Combine(cartella, "fascicolo.json")));
        var radice = documento.RootElement;

        var platea = radice.GetProperty("platea").GetString()!;
        var variante = MappaVarianti.TryGetValue(platea, out var v) ? v : platea;
        var dataIstruttoria = DateOnly.Parse(radice.GetProperty("data_istruttoria").GetString()!);

        var documenti = radice.GetProperty("documenti").EnumerateArray()
            .Select(d => new DocumentoFascicoloTest(PascalAKebab(d.GetProperty("tipo").GetString()!), d.GetProperty("tipo").GetString()! + ".marker"))
            .ToList();

        return new FascicoloTest(cartella, platea, variante, dataIstruttoria, documenti);
    }

    private static string PascalAKebab(string pascal)
    {
        var risultato = new System.Text.StringBuilder();
        for (var i = 0; i < pascal.Length; i++)
        {
            if (i > 0 && char.IsUpper(pascal[i]))
                risultato.Append('-');
            risultato.Append(char.ToLowerInvariant(pascal[i]));
        }
        return risultato.ToString();
    }

    public static async Task<HttpClient> ClientAutenticatoAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> fabbrica, string nomeUtente, string password)
    {
        var client = fabbrica.CreateClient();
        var risposta = await client.PostAsJsonAsync("/api/v1/auth/accedi", new { nome_utente = nomeUtente, password });
        risposta.EnsureSuccessStatusCode();
        var corpo = await risposta.Content.ReadFromJsonAsync<RispostaAccessoTest>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", corpo!.AccessToken);
        return client;
    }

    public static async Task<string> CreaPraticaAsync(HttpClient client, string definizioneId, string variante, DateOnly dataIstruttoria)
    {
        var richiesta = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pratiche")
        {
            Content = JsonContent.Create(new { definizione_id = definizioneId, variante, data_istruttoria = dataIstruttoria }),
        };
        richiesta.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var risposta = await client.SendAsync(richiesta);
        risposta.EnsureSuccessStatusCode();
        var pratica = await risposta.Content.ReadFromJsonAsync<PraticaTest>();
        return pratica!.Id;
    }

    /// <summary>Carica tutti i documenti del fascicolo e restituisce, per ciascuno, l'id REALE del
    /// documento (<c>DocumentoEntity.Id</c>, dalla risposta 201 — mai il tipo kebab: bug reale trovato
    /// nel percorso di verifica manuale di F3.11, vedi IstruttoriaWorker.cs) — i chiamanti che devono
    /// correggere un campo lo passano a <see cref="InviaCorrezioneAsync"/> esattamente come farebbe la
    /// UI reale (<c>app.js</c>: <c>data-doc="${doc.id}"</c>, mai il tipo).</summary>
    public static async Task<Dictionary<string, string>> CaricaDocumentiAsync(HttpClient client, string praticaId, FascicoloTest fascicolo)
    {
        var idPerTipo = new Dictionary<string, string>();
        foreach (var doc in fascicolo.Documenti)
        {
            using var form = new MultipartFormDataContent();
            var marcatore = System.Text.Encoding.UTF8.GetBytes(fascicolo.CartellaAssoluta);
            var contenutoFile = new ByteArrayContent(marcatore);
            form.Add(contenutoFile, "file", doc.NomeFile);
            form.Add(new StringContent(doc.TipoKebab), "tipo_documento");

            var richiesta = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/pratiche/{praticaId}/documenti") { Content = form };
            richiesta.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
            var risposta = await client.SendAsync(richiesta);
            risposta.EnsureSuccessStatusCode();
            var caricato = await risposta.Content.ReadFromJsonAsync<DocumentoCaricatoTest>();
            idPerTipo[doc.TipoKebab] = caricato!.Id;
        }
        return idPerTipo;
    }

    public static async Task<string> AvviaIstruttoriaAsync(HttpClient client, string praticaId)
    {
        var richiesta = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/pratiche/{praticaId}/istruttorie");
        richiesta.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var risposta = await client.SendAsync(richiesta);
        risposta.EnsureSuccessStatusCode();
        var corpo = await risposta.Content.ReadFromJsonAsync<EsecuzioneTest>();
        return corpo!.EsecuzioneId;
    }

    /// <summary>Attende l'esito interrogando <c>GET .../esito</c> a intervalli — niente SSE qui: un consumatore che preferisce interrogare invece di tenere aperta una connessione è un caso legittimo tanto quanto lo stream (docs/architettura/api-integrazione.md non impone il canale).</summary>
    public static async Task<EsitoTest> AttendiEsitoAsync(HttpClient client, string praticaId, TimeSpan timeout)
    {
        var scadenza = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < scadenza)
        {
            var risposta = await client.GetAsync($"/api/v1/pratiche/{praticaId}/esito");
            if (risposta.IsSuccessStatusCode)
                return AEsitoTest((await risposta.Content.ReadFromJsonAsync<EsportazioneEsitoRispostaTest>())!);
            await Task.Delay(200);
        }
        throw new TimeoutException($"Nessun esito per la pratica '{praticaId}' entro {timeout}.");
    }

    /// <summary>Come <see cref="AttendiEsitoAsync"/>, ma attende specificamente un esito con un <c>esecuzione.id</c> diverso da quello precedente — per un ricalcolo, dove l'esito "vecchio" resterebbe altrimenti indistinguibile da quello nuovo finché il worker non ha finito.</summary>
    public static async Task<EsitoTest> AttendiNuovoEsitoAsync(HttpClient client, string praticaId, string esecuzionePrecedenteId, TimeSpan timeout)
    {
        var scadenza = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < scadenza)
        {
            var risposta = await client.GetAsync($"/api/v1/pratiche/{praticaId}/esito");
            if (risposta.IsSuccessStatusCode)
            {
                var busta = await risposta.Content.ReadFromJsonAsync<EsportazioneEsitoRispostaTest>();
                if (busta!.Esecuzione.Id != esecuzionePrecedenteId)
                    return AEsitoTest(busta);
            }
            await Task.Delay(200);
        }
        throw new TimeoutException($"Nessun nuovo esito (diverso da '{esecuzionePrecedenteId}') per la pratica '{praticaId}' entro {timeout}.");
    }

    private static EsitoTest AEsitoTest(EsportazioneEsitoRispostaTest busta) => new(
        busta.Esito.Classe, busta.Esito.Titolo, busta.Esito.Motivazione, busta.Esecuzione.Id,
        busta.Esito.Cause.Select(c => new EvidenzaTest(c.Codice, c.Messaggio)).ToList());

    public static async Task<string> InviaCorrezioneAsync(HttpClient client, string praticaId, string documentoId, string campo, string valore, string motivazione)
    {
        var risposta = await client.PostAsJsonAsync($"/api/v1/pratiche/{praticaId}/correzioni", new { documento_id = documentoId, campo, valore, motivazione });
        if (!risposta.IsSuccessStatusCode)
            throw new InvalidOperationException($"status={risposta.StatusCode} corpo={await risposta.Content.ReadAsStringAsync()}");
        var corpo = await risposta.Content.ReadFromJsonAsync<CorrezioneAccettataTest>();
        return corpo!.EsecuzioneId;
    }

    public static async Task<List<CorrezioneTest>> ElencaCorrezioniAsync(HttpClient client, string praticaId)
    {
        var risposta = await client.GetAsync($"/api/v1/pratiche/{praticaId}/correzioni");
        risposta.EnsureSuccessStatusCode();
        return (await risposta.Content.ReadFromJsonAsync<List<CorrezioneTest>>())!;
    }

    public static async Task<HttpResponseMessage> InviaDecisioneAsync(HttpClient client, string praticaId, string esito, string? motivazione) =>
        await client.PostAsJsonAsync($"/api/v1/pratiche/{praticaId}/decisioni", new { esito, motivazione });

    public static async Task<string> PraticaStatoAsync(HttpClient client, string praticaId)
    {
        var risposta = await client.GetAsync($"/api/v1/pratiche/{praticaId}");
        risposta.EnsureSuccessStatusCode();
        var pratica = await risposta.Content.ReadFromJsonAsync<PraticaTest>();
        return pratica!.Stato;
    }

    public static async Task<List<DecisioneTest>> ElencaDecisioniAsync(HttpClient client, string praticaId)
    {
        var risposta = await client.GetAsync($"/api/v1/pratiche/{praticaId}/decisioni");
        risposta.EnsureSuccessStatusCode();
        return (await risposta.Content.ReadFromJsonAsync<List<DecisioneTest>>())!;
    }
}
