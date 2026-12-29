using System.Net;
using GECO.Omni.Cqs.Server.Tests.Infrastructure;
using Xunit;

namespace GECO.Omni.Cqs.Server.Tests;

/// <summary>Criterio di accettazione 2 (F3.2): "un utente del tenant A riceve 404 sulle pratiche del tenant B."</summary>
public sealed class IsolamentoTenantTests(ServerTestFactory fabbrica) : IClassFixture<ServerTestFactory>
{
    [Fact]
    public async Task Un_utente_riceve_404_su_una_pratica_di_un_altro_tenant()
    {
        var clientA = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var clientB = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantB, ServerTestFactory.PasswordChiaro);

        var praticaId = await FabbricaTest.CreaPraticaAsync(clientA, "cqs", "dipendente-privato", DateOnly.FromDateTime(DateTime.UtcNow));

        var trovataDalProprietario = await clientA.GetAsync($"/api/v1/pratiche/{praticaId}");
        Assert.Equal(HttpStatusCode.OK, trovataDalProprietario.StatusCode);

        var negataAllaltroTenant = await clientB.GetAsync($"/api/v1/pratiche/{praticaId}");
        Assert.Equal(HttpStatusCode.NotFound, negataAllaltroTenant.StatusCode);
    }

    [Fact]
    public async Task Lelenco_pratiche_di_un_tenant_non_include_quelle_di_un_altro()
    {
        var clientA = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var clientB = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantB, ServerTestFactory.PasswordChiaro);

        var praticaIdA = await FabbricaTest.CreaPraticaAsync(clientA, "cqs", "dipendente-privato", DateOnly.FromDateTime(DateTime.UtcNow));

        var rispostaB = await clientB.GetAsync("/api/v1/pratiche");
        var elencoB = await rispostaB.Content.ReadAsStringAsync();
        Assert.True(rispostaB.IsSuccessStatusCode, $"status={rispostaB.StatusCode} corpo={elencoB}");
        Assert.DoesNotContain(praticaIdA, elencoB);
    }

    [Fact]
    public async Task Un_utente_non_puo_caricare_documenti_su_una_pratica_di_un_altro_tenant()
    {
        var clientA = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var clientB = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantB, ServerTestFactory.PasswordChiaro);
        var praticaId = await FabbricaTest.CreaPraticaAsync(clientA, "cqs", "dipendente-privato", DateOnly.FromDateTime(DateTime.UtcNow));

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([1, 2, 3]), "file", "x.pdf");
        form.Add(new StringContent("documento-identita"), "tipo_documento");
        var richiesta = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/pratiche/{praticaId}/documenti") { Content = form };
        richiesta.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var risposta = await clientB.SendAsync(richiesta);
        Assert.Equal(HttpStatusCode.NotFound, risposta.StatusCode);
    }
}
