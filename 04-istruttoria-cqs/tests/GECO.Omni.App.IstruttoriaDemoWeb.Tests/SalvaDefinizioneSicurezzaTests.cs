using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// Tappa 0: prima di questo fix, <c>POST /api/definizioni/salva</c>
/// non validava <c>body.Id</c> (finiva verbatim in un <c>Path.Combine</c> poi <c>File.WriteAllText</c> —
/// un id come <c>"../../../qualcosa"</c> scriveva fuori dalla cartella prevista) e non richiedeva
/// alcuna autenticazione. Verifica entrambe le barriere.
/// </summary>
public sealed class SalvaDefinizioneSicurezzaTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Senza_header_X_Admin_Key_rifiuta_con_401()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/definizioni/salva", new { id = "test-prodotto", yaml = "schema: 1" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Con_chiave_admin_configurata_ma_header_assente_rifiuta_comunque_con_401()
    {
        using var fabbricaConChiave = ConAdminApiKey("chiave-di-test");
        using var client = fabbricaConChiave.CreateClient();

        var response = await client.PostAsJsonAsync("/api/definizioni/salva", new { id = "test-prodotto", yaml = "schema: 1" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("../../../windows/win")]
    [InlineData("..\\..\\..\\windows\\win")]
    [InlineData("../altra-cartella/file")]
    [InlineData("id con spazi")]
    [InlineData("ID-MAIUSCOLO")]
    public async Task Id_non_conforme_al_formato_e_rifiutato_prima_di_scrivere_su_disco(string idMalevolo)
    {
        using var fabbricaConChiave = ConAdminApiKey("chiave-di-test");
        using var client = fabbricaConChiave.CreateClient();
        client.DefaultRequestHeaders.Add("X-Admin-Key", "chiave-di-test");

        var response = await client.PostAsJsonAsync("/api/definizioni/salva", new { id = idMalevolo, yaml = "schema: 1" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Id_conforme_ma_definizione_non_valida_e_rifiutata_dal_validatore_non_scrive_su_disco()
    {
        using var fabbricaConChiave = ConAdminApiKey("chiave-di-test");
        using var client = fabbricaConChiave.CreateClient();
        client.DefaultRequestHeaders.Add("X-Admin-Key", "chiave-di-test");

        var response = await client.PostAsJsonAsync("/api/definizioni/salva", new { id = "prodotto-di-test-mai-scritto", yaml = "schema: 1" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private WebApplicationFactory<Program> ConAdminApiKey(string chiave) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GECOOmniDemo:AdminApiKey"] = chiave,
            })));
}
