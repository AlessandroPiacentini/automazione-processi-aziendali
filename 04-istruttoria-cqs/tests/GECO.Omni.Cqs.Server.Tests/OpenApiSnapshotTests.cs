using System.Text.Json;
using GECO.Omni.Cqs.Server.Tests.Infrastructure;
using Xunit;

namespace GECO.Omni.Cqs.Server.Tests;

/// <summary>Criterio di accettazione 5 (F3.2, ADR-10): "lo snapshot OpenAPI in docs/api/openapi-v1.json coincide con quello generato" — un cambio del contratto è intenzionale e dichiarato, non un incidente silenzioso.</summary>
public sealed class OpenApiSnapshotTests(ServerTestFactory fabbrica) : IClassFixture<ServerTestFactory>
{
    [Fact]
    public async Task Lo_snapshot_openapi_committato_coincide_con_quello_generato_dallhost()
    {
        var client = fabbrica.CreateClient();
        var risposta = await client.GetAsync("/openapi/v1.json");
        risposta.EnsureSuccessStatusCode();
        var generato = await risposta.Content.ReadAsStringAsync();

        var percorsoSnapshot = Path.Combine(fabbrica.RepoRoot, "docs", "api", "openapi-v1.json");
        Assert.True(File.Exists(percorsoSnapshot),
            $"Snapshot mancante: '{percorsoSnapshot}'. Generarlo con lo strumento dedicato (strumenti-temp/genera_openapi_snapshot.py o equivalente) e committarlo.");

        var committato = await File.ReadAllTextAsync(percorsoSnapshot);

        // Confronto strutturale, non byte-per-byte: l'ordine delle proprietà non è parte del
        // contratto, il CONTENUTO sì — "servers[].url" è escluso di proposito, è l'indirizzo reale su
        // cui il processo ascolta in QUESTA esecuzione (porta del test server incluso), mai lo stesso
        // due volte per costruzione e comunque non parte del contratto (percorsi/schemi/parametri).
        var normalizzatoGenerato = Normalizza(generato);
        var normalizzatoCommittato = Normalizza(committato);

        Assert.True(normalizzatoGenerato == normalizzatoCommittato,
            "Lo snapshot OpenAPI generato dall'host differisce da 'docs/api/openapi-v1.json' — se il cambio è intenzionale, rigenerare e committare lo snapshot; se non lo è, il contratto è cambiato per errore.");
    }

    private static string Normalizza(string json)
    {
        using var documento = JsonDocument.Parse(json);
        var nodo = System.Text.Json.Nodes.JsonNode.Parse(documento.RootElement.GetRawText())!.AsObject();
        nodo.Remove("servers");
        return nodo.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
