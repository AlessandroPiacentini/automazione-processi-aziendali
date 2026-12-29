using System.Text.Json;
using GECO.Omni.Cqs.Server.Tests.Infrastructure;
using Json.Schema;
using Xunit;

namespace GECO.Omni.Cqs.Server.Tests;

/// <summary>
/// F3.6: <c>GET /pratiche/{id}/esito</c> conforme a <c>docs/api/esito-pratica.v1.schema.json</c>
/// (JSON Schema 2020-12). Criterio di accettazione esplicito del WP: per tutti i 43 fascicoli del
/// corpus il documento prodotto valida contro lo schema, e l'esempio committato valida.
/// </summary>
public sealed class EsportazioneEsitoSchemaTests(ServerTestFactory fabbrica) : IClassFixture<ServerTestFactory>
{
    [Fact]
    public void Lesempio_committato_valida_contro_lo_schema()
    {
        var schema = CaricaSchema();
        using var esempio = JsonDocument.Parse(File.ReadAllText(Path.Combine(fabbrica.RepoRoot, "docs", "api", "esempio-esito-pratica.v1.json")));
        var risultato = schema.Evaluate(esempio.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
        Assert.True(risultato.IsValid, DettaglioErrori(risultato));
    }

    [Fact]
    public async Task Lesito_esportato_di_tutti_i_43_fascicoli_del_corpus_valida_contro_lo_schema()
    {
        var schema = CaricaSchema();
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);

        var cartellaCorpus = Path.Combine(fabbrica.RepoRoot, "data", "demo_per_caso");
        var cartelleFascicolo = Directory.GetFiles(cartellaCorpus, "fascicolo.json", SearchOption.AllDirectories)
            .Select(p => Path.GetDirectoryName(p)!)
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(43, cartelleFascicolo.Count); // la prova ha senso solo sul corpus intero dichiarato dal WP (07-roadmap-work-package.md, F3.6)

        var falliti = new List<string>();
        foreach (var cartellaFascicolo in cartelleFascicolo)
        {
            var casoId = Path.GetFileName(Path.GetDirectoryName(cartellaFascicolo))!;
            var fascicoloId = Path.GetFileName(cartellaFascicolo);
            var etichetta = $"{casoId}/{fascicoloId}";
            try
            {
                var fascicolo = FabbricaTest.LeggiFascicolo(fabbrica.RepoRoot, casoId, fascicoloId);
                var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", fascicolo.Variante, fascicolo.DataIstruttoria);
                await FabbricaTest.CaricaDocumentiAsync(client, praticaId, fascicolo);
                await FabbricaTest.AvviaIstruttoriaAsync(client, praticaId);

                var corpo = await AttendiEsitoGrezzoAsync(client, praticaId, TimeSpan.FromSeconds(30));
                using var documento = JsonDocument.Parse(corpo);
                var esito = schema.Evaluate(documento.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
                if (!esito.IsValid)
                    falliti.Add($"{etichetta}: {DettaglioErrori(esito)}");
            }
            catch (Exception ex)
            {
                falliti.Add($"{etichetta}: eccezione {ex.GetType().Name}: {ex.Message}");
            }
        }

        Assert.True(falliti.Count == 0, $"{falliti.Count}/{cartelleFascicolo.Count} fascicoli non validano contro lo schema:\n" + string.Join("\n", falliti));
    }

    // JsonSchema.Net registra ogni schema caricato per $id in un registro GLOBALE al processo:
    // ricaricare due volte lo stesso file (un [Fact] per test, entrambi in questa classe) lancia
    // "Overwriting registered schemas is not permitted" alla seconda chiamata — non un problema del
    // prodotto, un dettaglio della libreria di validazione. Caricato una sola volta per l'intero run.
    private static readonly Lazy<JsonSchema> SchemaCache = new(() =>
        JsonSchema.FromText(File.ReadAllText(Path.Combine(TrovaRadiceRepo(AppContext.BaseDirectory), "docs", "api", "esito-pratica.v1.schema.json"))));

    private static JsonSchema CaricaSchema() => SchemaCache.Value;

    private static string TrovaRadiceRepo(string partenza)
    {
        var dir = new DirectoryInfo(partenza);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Radice del repository non trovata.");
    }

    private static async Task<string> AttendiEsitoGrezzoAsync(HttpClient client, string praticaId, TimeSpan timeout)
    {
        var scadenza = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < scadenza)
        {
            var risposta = await client.GetAsync($"/api/v1/pratiche/{praticaId}/esito");
            if (risposta.IsSuccessStatusCode)
                return await risposta.Content.ReadAsStringAsync();
            await Task.Delay(200);
        }
        throw new TimeoutException($"Nessun esito per la pratica '{praticaId}' entro {timeout}.");
    }

    private static string DettaglioErrori(EvaluationResults risultato)
    {
        var dettagli = (risultato.Details ?? [])
            .Where(d => !d.IsValid && d.Errors is not null)
            .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Key}={e.Value}"))
            .Take(10);
        return string.Join(" | ", dettagli);
    }
}
