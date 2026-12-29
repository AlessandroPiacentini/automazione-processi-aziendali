using System.Net;
using System.Net.Http.Json;
using GECO.Omni.Cqs.Server.Decisioni;
using GECO.Omni.Cqs.Server.Tests.Infrastructure;
using GECO.Omni.Istruttoria.Persistenza.Modello;
using Xunit;

namespace GECO.Omni.Cqs.Server.Tests;

/// <summary>F3.4 (ADR-13 "il sistema non decide mai"): decisione dell'operatore, pratica decisa immutabile.</summary>
public sealed class DecisioniTests(ServerTestFactory fabbrica) : IClassFixture<ServerTestFactory>
{
    [Fact]
    public async Task Decidere_approvata_rende_la_pratica_decisa_e_immutabile()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var fascicolo = FabbricaTest.LeggiFascicolo(fabbrica.RepoRoot, "01-pulito", "03-pensionato-pulito-bottigliero");
        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", fascicolo.Variante, fascicolo.DataIstruttoria);
        await FabbricaTest.CaricaDocumentiAsync(client, praticaId, fascicolo);
        await FabbricaTest.AvviaIstruttoriaAsync(client, praticaId);
        var esito = await FabbricaTest.AttendiEsitoAsync(client, praticaId, TimeSpan.FromSeconds(30));

        var risposta = await FabbricaTest.InviaDecisioneAsync(client, praticaId, EsitoDecisioneValori.Approvata,
            "Fascicolo completo e coerente, verificato manualmente.");
        Assert.Equal(HttpStatusCode.Created, risposta.StatusCode);
        var decisione = await risposta.Content.ReadFromJsonAsync<DecisioneTest>();
        Assert.Equal(esito.EsecuzioneId, decisione!.EsecuzioneId);
        Assert.Equal(EsitoDecisioneValori.Approvata, decisione.Esito);
        Assert.Equal(ServerTestFactory.UtenteTenantA, decisione.Autore);

        // Stato terminale — architettura §6, "una pratica Decisa non si modifica più".
        Assert.Equal(StatoPraticaValori.Decisa, await FabbricaTest.PraticaStatoAsync(client, praticaId));

        // Nessuna correzione ulteriore ammessa (F3.3: solo in-revisione).
        var correzione = await client.PostAsJsonAsync($"/api/v1/pratiche/{praticaId}/correzioni",
            new { documento_id = "documento-identita", campo = "Nome", valore = "X", motivazione = "motivazione sufficientemente lunga" });
        Assert.Equal(HttpStatusCode.Conflict, correzione.StatusCode);
        Assert.Contains("PRATICA_NON_IN_REVISIONE", await correzione.Content.ReadAsStringAsync());

        // Nessuna nuova istruttoria ammessa — bug reale trovato scrivendo questo test (fino a qui il
        // controllo esisteva solo per 'in-elaborazione'): vedi IstruttorieEndpoints, fix in questo WP.
        var richiestaIstruttoria = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/pratiche/{praticaId}/istruttorie");
        richiestaIstruttoria.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var nuovaIstruttoria = await client.SendAsync(richiestaIstruttoria);
        Assert.Equal(HttpStatusCode.Conflict, nuovaIstruttoria.StatusCode);
        Assert.Contains("PRATICA_NON_MODIFICABILE", await nuovaIstruttoria.Content.ReadAsStringAsync());

        // Nessuna seconda decisione ammessa.
        var secondaDecisione = await FabbricaTest.InviaDecisioneAsync(client, praticaId, EsitoDecisioneValori.Respinta, "seconda decisione, non ammessa");
        Assert.Equal(HttpStatusCode.Conflict, secondaDecisione.StatusCode);
        Assert.Contains("PRATICA_NON_IN_REVISIONE", await secondaDecisione.Content.ReadAsStringAsync());

        var elenco = await FabbricaTest.ElencaDecisioniAsync(client, praticaId);
        Assert.Single(elenco);
        Assert.Equal(EsitoDecisioneValori.Approvata, elenco[0].Esito);
    }

    [Fact]
    public async Task Esito_non_valido_restituisce_422()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var fascicolo = FabbricaTest.LeggiFascicolo(fabbrica.RepoRoot, "01-pulito", "03-pensionato-pulito-bottigliero");
        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", fascicolo.Variante, fascicolo.DataIstruttoria);
        await FabbricaTest.CaricaDocumentiAsync(client, praticaId, fascicolo);
        await FabbricaTest.AvviaIstruttoriaAsync(client, praticaId);
        await FabbricaTest.AttendiEsitoAsync(client, praticaId, TimeSpan.FromSeconds(30));

        var risposta = await FabbricaTest.InviaDecisioneAsync(client, praticaId, "boh", "motivazione qualunque");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, risposta.StatusCode);
        Assert.Contains("ESITO_DECISIONE_NON_VALIDO", await risposta.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Decidere_su_pratica_in_bozza_restituisce_409()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", "dipendente-privato", DateOnly.FromDateTime(DateTime.UtcNow));

        var risposta = await FabbricaTest.InviaDecisioneAsync(client, praticaId, EsitoDecisioneValori.Approvata, "motivazione qualunque");
        Assert.Equal(HttpStatusCode.Conflict, risposta.StatusCode);
        Assert.Contains("PRATICA_NON_IN_REVISIONE", await risposta.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Decidere_pratica_di_un_altro_tenant_restituisce_404()
    {
        var clientA = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var clientB = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantB, ServerTestFactory.PasswordChiaro);
        var praticaId = await FabbricaTest.CreaPraticaAsync(clientA, "cqs", "dipendente-privato", DateOnly.FromDateTime(DateTime.UtcNow));

        var risposta = await FabbricaTest.InviaDecisioneAsync(clientB, praticaId, EsitoDecisioneValori.Approvata, "motivazione qualunque");
        Assert.Equal(HttpStatusCode.NotFound, risposta.StatusCode);
    }

    /// <summary>
    /// Regola di ruolo (§3.4/§4: "VerificaRafforzata solo approvatore") verificata in isolamento sulla
    /// logica pura di <see cref="DecisioniRepository.EProvaVerificaRafforzata"/> — non end-to-end via
    /// HTTP: nessun WP fin qui collega l'AML/PEP all'orchestratore (il worker passa sempre
    /// <c>amlClienteId: null</c>), quindi nessuna richiesta reale a questo host può produrre oggi un
    /// <see cref="EsitoPraticaEntity"/> con questo segnale. Dichiarato anche nel codice e nel rapporto:
    /// non un ramo finto spacciato per completo, un ramo pronto ma oggi irraggiungibile dall'API.
    /// </summary>
    [Theory]
    [InlineData("Bloccato — verifica rafforzata richiesta", "", true)]
    [InlineData("Verde", "cliente PEP, richiede attenzione", true)]
    [InlineData("Rosso", "quadratura non torna sul netto certificato", false)]
    [InlineData("Verde", "fascicolo completo e coerente", false)]
    public void EProvaVerificaRafforzata_riconosce_solo_i_segnali_dichiarati(string titolo, string motivazione, bool atteso)
    {
        var esito = new EsitoPraticaEntity { EsecuzioneId = "x", Classe = "Ambra", Titolo = titolo, Motivazione = motivazione };
        Assert.Equal(atteso, DecisioniRepository.EProvaVerificaRafforzata(esito));
    }

    [Fact]
    public void EProvaVerificaRafforzata_con_esito_nullo_e_falso()
    {
        Assert.False(DecisioniRepository.EProvaVerificaRafforzata(null));
    }
}
