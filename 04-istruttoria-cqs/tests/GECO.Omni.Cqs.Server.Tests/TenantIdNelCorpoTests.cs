using System.Net;
using System.Net.Http.Json;
using GECO.Omni.Cqs.Server.Tests.Infrastructure;
using Xunit;

namespace GECO.Omni.Cqs.Server.Tests;

/// <summary>Criterio di accettazione 3 (F3.2): "una richiesta con tenant_id nel corpo è rifiutata."</summary>
public sealed class TenantIdNelCorpoTests(ServerTestFactory fabbrica) : IClassFixture<ServerTestFactory>
{
    [Fact]
    public async Task Una_richiesta_con_tenant_id_nel_corpo_e_rifiutata_con_400()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var richiesta = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pratiche")
        {
            Content = JsonContent.Create(new { definizione_id = "cqs", variante = "dipendente-privato", tenant_id = "un-tenant-qualsiasi" }),
        };
        richiesta.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var risposta = await client.SendAsync(richiesta);

        Assert.Equal(HttpStatusCode.BadRequest, risposta.StatusCode);
        var corpo = await risposta.Content.ReadAsStringAsync();
        Assert.Contains("TENANT_ID_NEL_CORPO", corpo);
    }

    [Fact]
    public async Task Una_richiesta_senza_tenant_id_nel_corpo_procede_normalmente()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var richiesta = new HttpRequestMessage(HttpMethod.Post, "/api/v1/pratiche")
        {
            Content = JsonContent.Create(new { definizione_id = "cqs", variante = "dipendente-privato" }),
        };
        richiesta.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var risposta = await client.SendAsync(richiesta);

        Assert.Equal(HttpStatusCode.Created, risposta.StatusCode);
    }
}
