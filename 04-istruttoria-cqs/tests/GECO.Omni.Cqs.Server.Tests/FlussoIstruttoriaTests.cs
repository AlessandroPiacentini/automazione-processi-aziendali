using GECO.Omni.Cqs.Server.Tests.Infrastructure;
using Xunit;

namespace GECO.Omni.Cqs.Server.Tests;

/// <summary>Criterio di accettazione 1 (F3.2): "crea pratica → carica documenti di un fascicolo del corpus → istruisci (estrattore da ground truth) → esito coincidente con esiti-attesi.json".</summary>
public sealed class FlussoIstruttoriaTests(ServerTestFactory fabbrica) : IClassFixture<ServerTestFactory>
{
    [Fact]
    public async Task Fascicolo_pulito_produce_lesito_verde_atteso()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var fascicolo = FabbricaTest.LeggiFascicolo(fabbrica.RepoRoot, "01-pulito", "01-pensionato-pulito-mezzetta");

        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", fascicolo.Variante, fascicolo.DataIstruttoria);
        await FabbricaTest.CaricaDocumentiAsync(client, praticaId, fascicolo);
        await FabbricaTest.AvviaIstruttoriaAsync(client, praticaId);

        var esito = await FabbricaTest.AttendiEsitoAsync(client, praticaId, TimeSpan.FromSeconds(30));

        // esiti-attesi.json, "01-pulito": { "tipo": "successo" } → ClasseEsito.Verde → esportazione "proposta_di_delibera" (mappatura F3.6).
        Assert.Equal("proposta_di_delibera", esito.Classe);
    }

    [Fact]
    public async Task Fascicolo_con_documento_scaduto_produce_lesito_rosso_atteso()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var fascicolo = FabbricaTest.LeggiFascicolo(fabbrica.RepoRoot, "10-doc-scaduto", "285-privato-doc-scaduto-ferrucci");

        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", fascicolo.Variante, fascicolo.DataIstruttoria);
        await FabbricaTest.CaricaDocumentiAsync(client, praticaId, fascicolo);
        await FabbricaTest.AvviaIstruttoriaAsync(client, praticaId);

        var esito = await FabbricaTest.AttendiEsitoAsync(client, praticaId, TimeSpan.FromSeconds(30));

        // esiti-attesi.json, "10-doc-scaduto": { "tipo": "confronto-bloccante" } → ClasseEsito.Rosso → esportazione "bloccato" (mappatura F3.6).
        Assert.Equal("bloccato", esito.Classe);
    }

    [Fact]
    public async Task La_pratica_passa_a_in_revisione_dopo_listruttoria()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var fascicolo = FabbricaTest.LeggiFascicolo(fabbrica.RepoRoot, "01-pulito", "02-pensionato-pulito-versace");

        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", fascicolo.Variante, fascicolo.DataIstruttoria);
        await FabbricaTest.CaricaDocumentiAsync(client, praticaId, fascicolo);
        await FabbricaTest.AvviaIstruttoriaAsync(client, praticaId);
        await FabbricaTest.AttendiEsitoAsync(client, praticaId, TimeSpan.FromSeconds(30));

        var risposta = await client.GetAsync($"/api/v1/pratiche/{praticaId}");
        risposta.EnsureSuccessStatusCode();
        var corpo = await risposta.Content.ReadAsStringAsync();
        Assert.Contains("\"in-revisione\"", corpo);
    }
}
