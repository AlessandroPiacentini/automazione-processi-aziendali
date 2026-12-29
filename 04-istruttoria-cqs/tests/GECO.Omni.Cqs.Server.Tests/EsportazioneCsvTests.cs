using System.Net.Mime;
using GECO.Omni.Cqs.Server.Tests.Infrastructure;
using Xunit;

namespace GECO.Omni.Cqs.Server.Tests;

/// <summary>F3.6: "esportazione CSV per elenchi di pratiche" (docs/architettura/api-integrazione.md §7).</summary>
public sealed class EsportazioneCsvTests(ServerTestFactory fabbrica) : IClassFixture<ServerTestFactory>
{
    [Fact]
    public async Task GET_pratiche_con_formato_csv_restituisce_unintestazione_e_una_riga_per_pratica()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", "dipendente-privato", DateOnly.FromDateTime(DateTime.UtcNow));

        var risposta = await client.GetAsync("/api/v1/pratiche?formato=csv");
        risposta.EnsureSuccessStatusCode();
        Assert.Equal("text/csv", risposta.Content.Headers.ContentType?.MediaType);

        var csv = await risposta.Content.ReadAsStringAsync();
        var righe = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.True(righe.Length >= 2, $"attese almeno intestazione + 1 riga, trovate {righe.Length}: {csv}");
        Assert.Equal("id,riferimento_esterno,definizione_id,variante,variante_origine,stato,data_istruttoria,creata_il,creata_da,numero_documenti", righe[0]);
        Assert.Contains(righe, r => r.StartsWith(praticaId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Senza_formato_lelenco_resta_JSON_come_prima_di_F36()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var risposta = await client.GetAsync("/api/v1/pratiche");
        risposta.EnsureSuccessStatusCode();
        Assert.Equal(MediaTypeNames.Application.Json, risposta.Content.Headers.ContentType?.MediaType);
    }
}
