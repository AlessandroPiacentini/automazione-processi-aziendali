using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// P4: per ognuno dei 16 casi della galleria
/// (<c>data/demo_per_caso/00-INDICE.md</c>), fa girare dal vivo il primo fascicolo del caso e verifica
/// che il segnale dichiarato in <c>data/demo_per_caso/esiti-attesi.json</c> (esposto da
/// <c>GET /api/esempi</c> come <c>esitoAtteso</c>) sia davvero quello prodotto — non quello che la
/// descrizione del caso *promette* in prosa, quello che il motore *fa* in un run reale. Questo è
/// esattamente il collegamento che mancava: prima di questo test, corpus (<c>data/demo_per_caso</c>) e
/// configurazione (<c>data/definizioni/prodotti/cqs.yaml</c>) potevano disallinearsi senza che nulla lo
/// segnalasse (i bug P0/P1 dello stesso lavoro ne sono la prova).
///
/// <c>[Trait("Category","Integration")]</c>: richiede un provider LLM live (stessa catena
/// <c>LLM_API_KEY</c>/<c>OPENROUTER_API_KEY</c>/<c>OPENAI_API_KEY</c> o user-secrets di
/// <c>App.IstruttoriaDemoWeb</c> — vedi il suo <c>CLAUDE.md</c>, sezione P1), escluso dal filtro
/// <c>Category!=Integration</c> usato ovunque nel resto del repo.
///
/// Il nodo <c>coerenza</c> (giudice AI) ha un bug live noto e non ancora risolto (vedi
/// <c>App.IstruttoriaDemoWeb/CLAUDE.md</c>, sezione P1): può non raggiungere mai uno stato terminale,
/// producendo <c>outcome cls=red title="Errore — controllo non concluso"</c> al posto del segnale
/// promesso. Per i casi il cui <c>esitoAtteso.nodo</c> è <c>coerenza</c> (o per il percorso "successo"
/// che deve comunque attraversarlo), questo fallisce comunque (xUnit v2.9.3 non ha uno skip dinamico
/// come v3) — ma con un messaggio che nomina esplicitamente quel sintomo noto, distinguibile a colpo
/// d'occhio da un fallimento vero (segnale sbagliato, nodo sbagliato). Nessun'asserzione è indebolita.
/// </summary>
[Trait("Category", "Integration")]
public sealed class EsempiGalleriaAcceptanceTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    /// <summary>Caso → primo fascicolo elencato in <c>00-INDICE.md</c> §"Fascicoli inclusi per caso".</summary>
    public static IEnumerable<object[]> Casi() =>
    [
        ["01-pulito", "01-pensionato-pulito-mezzetta"],
        ["02-quota-satura", "81-pensionato-quota-satura-vattimo"],
        ["03-quota-vitale", "290-pensionato-quota-vitale-tomasini"],
        ["04-doppio-quinto", "288-statale-doppio-quinto-cabrini"],
        ["05-incoerenza-cu-busta", "82-pensionato-incoerenza-cu-busta-accardo"],
        ["06-incoerenza-datore", "281-privato-incoerenza-datore-piazzi"],
        ["07-incoerenza-qualifica", "282-privato-incoerenza-qualifica-nordio"],
        ["08-incoerenza-anzianita-tfr", "283-privato-incoerenza-anzianita-tfr-govoni"],
        ["09-doc-mancante", "83-pensionato-doc-mancante-turrini"],
        ["10-doc-scaduto", "285-privato-doc-scaduto-ferrucci"],
        ["11-iban-errato", "280-privato-iban-errato-tencalla"],
        ["12-nato-estero", "279-privato-nato-estero-sandi"],
        ["13-part-time", "277-privato-part-time-antonello"],
        ["14-quattordicesima", "278-privato-quattordicesima-crespi"],
        ["15-bassa-qualita", "84-pensionato-bassa-qualita-canali"],
        ["16-pep", "284-privato-pep-foa"],
    ];

    [Theory]
    [MemberData(nameof(Casi))]
    public async Task Il_caso_produce_il_segnale_dichiarato_in_esiti_attesi(string casoId, string fascicoloId)
    {
        using var client = factory.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(5);

        var esitoAtteso = await TrovaEsitoAttesoAsync(client, casoId);
        Assert.True(esitoAtteso is not null, $"'{casoId}' non ha un esitoAtteso in esiti-attesi.json — ogni caso della galleria deve dichiarare cosa dimostra (P4).");

        var uploadResponse = await client.PostAsync($"/api/esempi/{casoId}/{fascicoloId}", content: null);
        Assert.True(uploadResponse.IsSuccessStatusCode, $"caricamento di '{casoId}/{fascicoloId}' fallito: {uploadResponse.StatusCode} {await uploadResponse.Content.ReadAsStringAsync()}");
        using var uploadJson = JsonDocument.Parse(await uploadResponse.Content.ReadAsStringAsync());
        var uploadId = uploadJson.RootElement.GetProperty("uploadId").GetString()!;

        var (stadi, esito) = await EseguiEStreamaAsync(client, uploadId);
        Assert.True(esito is not null, $"'{casoId}': nessun evento outcome ricevuto entro il timeout.");

        VerificaSegnale(casoId, esitoAtteso!, stadi, esito!);
    }

    private static async Task<EsitoAttesoDto?> TrovaEsitoAttesoAsync(HttpClient client, string casoId)
    {
        var esempi = await client.GetFromJsonAsync<List<CasoDto>>("/api/esempi", JsonOpts);
        return esempi?.FirstOrDefault(c => c.Id == casoId)?.EsitoAtteso;
    }

    private static void VerificaSegnale(string casoId, EsitoAttesoDto atteso, Dictionary<string, string> stadi, OutcomeDto esito)
    {
        // Nessuno skip qui (xUnit v2.9.3 non ha Assert.Skip — quello è xUnit v3): se il nodo
        // `coerenza` non si conclude mai, questo
        // test fallisce onestamente, con un messaggio che nomina la causa nota invece di nasconderla —
        // "non indebolire le asserzioni per aggirarlo" (istruzione esplicita di P4).
        if (esito.Title == "Errore — controllo non concluso" && (atteso.Nodo == "coerenza" || atteso.Tipo == "successo"))
            Assert.Fail($"'{casoId}': bug live noto sul nodo 'coerenza' (vedi App.IstruttoriaDemoWeb/CLAUDE.md P1), non un fallimento di questo test — outcome: {esito.Title} / {esito.Reason}");

        if (atteso.Nodo is not null)
        {
            Assert.True(stadi.TryGetValue(atteso.Nodo, out var statoNodo), $"'{casoId}': il nodo '{atteso.Nodo}' non ha mai raggiunto uno stato (nessun evento stage ricevuto).");
            var statoAtteso = atteso.Tipo == "successo" ? "pass" : "block";
            Assert.True(statoNodo == statoAtteso, $"'{casoId}': nodo '{atteso.Nodo}' atteso '{statoAtteso}', trovato '{statoNodo}' — outcome: {esito.Title} / {esito.Reason}");
        }

        var clsAtteso = atteso.Tipo switch
        {
            "successo" => "green",
            "integrazione" => "amber",
            "gate-qualita" => "amber",
            "aml-match" => "amber",
            _ => "red",
        };
        Assert.True(esito.Cls == clsAtteso, $"'{casoId}': outcome.cls atteso '{clsAtteso}', trovato '{esito.Cls}' — {esito.Title} / {esito.Reason}");

        if (atteso.Contiene is { Length: > 0 } sottostringa)
        {
            // Punto 0: il fix P0 di una sessione precedente
            // ha tolto la ripetizione del dettaglio dal 'reason' prosastico, lasciandolo solo in
            // 'evidence' (comportamento corretto, validato dal vivo dall'utente) — questo test
            // cercava la sottostringa solo in Reason e non è stato aggiornato insieme al fix.
            // Cerca in entrambi: il segnale può legittimamente vivere nell'uno o nell'altro.
            var testoEvidenza = string.Join(" ", (esito.Evidence ?? []).SelectMany(e => new[] { e.K, e.V }));
            Assert.True(
                esito.Reason.Contains(sottostringa, StringComparison.OrdinalIgnoreCase) ||
                testoEvidenza.Contains(sottostringa, StringComparison.OrdinalIgnoreCase),
                $"'{casoId}': sottostringa '{sottostringa}' non trovata né in Reason ('{esito.Reason}') né in Evidence ('{testoEvidenza}').");
        }
    }

    /// <summary>Consuma lo stream SSE di <c>GET /api/istruisci</c> fino a <c>event: done</c> — stato finale per nodo (ultimo <c>stage</c> ricevuto) più l'evento <c>outcome</c>.</summary>
    private static async Task<(Dictionary<string, string> Stadi, OutcomeDto? Esito)> EseguiEStreamaAsync(HttpClient client, string uploadId)
    {
        using var response = await client.GetAsync($"/api/istruisci?upload={uploadId}", HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();

        using var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        var stadi = new Dictionary<string, string>();
        OutcomeDto? esito = null;
        string? tipoEvento = null;

        while (await reader.ReadLineAsync() is { } riga)
        {
            if (riga.StartsWith("event: ", StringComparison.Ordinal))
            {
                tipoEvento = riga["event: ".Length..];
                if (tipoEvento == "done")
                    break;
            }
            else if (riga.StartsWith("data: ", StringComparison.Ordinal))
            {
                var dati = riga["data: ".Length..];
                if (tipoEvento == "stage")
                {
                    var s = JsonSerializer.Deserialize<StageDto>(dati, JsonOpts)!;
                    stadi[s.StageId] = s.Status;
                }
                else if (tipoEvento == "outcome")
                {
                    esito = JsonSerializer.Deserialize<OutcomeDto>(dati, JsonOpts);
                }
            }
        }

        return (stadi, esito);
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private sealed record CasoDto(string Id, string? Titolo, string? Descrizione, EsitoAttesoDto? EsitoAtteso);
    private sealed record EsitoAttesoDto(string Tipo, string? Nodo, string? Contiene);
    private sealed record StageDto(string StageId, string Status, string? Detail);
    private sealed record OutcomeDto(string Cls, string Title, string Reason, IReadOnlyList<EvidenceDto>? Evidence);
    private sealed record EvidenceDto(string K, string V);
}
