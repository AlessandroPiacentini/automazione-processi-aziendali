using System.Net;
using System.Net.Http.Json;
using GECO.Omni.Cqs.Server.Tests.Infrastructure;
using Xunit;

namespace GECO.Omni.Cqs.Server.Tests;

/// <summary>F3.3 (ADR-05): correzione del campo, ricalcolo deterministico, storico.</summary>
public sealed class CorrezioniTests(ServerTestFactory fabbrica) : IClassFixture<ServerTestFactory>
{
    [Fact]
    public async Task Correggere_il_netto_di_antonello_rilancia_il_calcolo_e_cambia_rata_ed_erogabile_senza_chiamare_lestrattore()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var fascicolo = FabbricaTest.LeggiFascicolo(fabbrica.RepoRoot, "13-part-time", "277-privato-part-time-antonello");

        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", fascicolo.Variante, fascicolo.DataIstruttoria);
        // Id REALI del documento (DocumentoEntity.Id), non il tipo kebab — la stessa cosa che la UI
        // reale invia (app.js: data-doc="${doc.id}"), non il nome del tipo di documento.
        var documentoIdPerTipo = await FabbricaTest.CaricaDocumentiAsync(client, praticaId, fascicolo);
        await FabbricaTest.AvviaIstruttoriaAsync(client, praticaId);
        var esitoIniziale = await FabbricaTest.AttendiEsitoAsync(client, praticaId, TimeSpan.FromSeconds(30));

        Assert.Equal("proposta_di_delibera", esitoIniziale.Classe); // esiti-attesi.json, "13-part-time": successo (mappatura F3.6: Verde -> proposta_di_delibera)
        var rataIniziale = EstraiEvidenza(esitoIniziale, "RataMassima");
        var erogabileIniziale = EstraiEvidenza(esitoIniziale, "ImportoErogabileStimato");
        Assert.True(rataIniziale is not null && erogabileIniziale is not null,
            $"evidenza mancante — classe={esitoIniziale.Classe} titolo={esitoIniziale.Titolo} motivazione={esitoIniziale.Motivazione} evidenza=[{string.Join(", ", (esitoIniziale.Evidenza ?? []).Select(e => $"{e.Chiave}={e.Valore}"))}]");

        var chiamateEstrattorePrimaDelRicalcolo = fabbrica.ContatoreEstrattore.Chiamate;
        Assert.True(chiamateEstrattorePrimaDelRicalcolo > 0); // l'estrazione iniziale L'ha davvero chiamato

        // BustaPaga.gt.json (277-antonello): NettoMensile 1528.50, CessioniODelegheInCorso 0.00 — lo
        // dimezzo. Il netto compare su DUE documenti che devono quadrare fra loro
        // (netto-certificato-quadra: NettoMensileCertificato = NettoMensile + CessioniODelegheInCorso)
        // — correggerne uno solo produce onestamente un blocco di quadratura, non un errore del
        // meccanismo: due correzioni in sequenza, come farebbe davvero un operatore.
        const string nettoCorretto = "764.25";
        var esecuzioneRicalcolo1 = await FabbricaTest.InviaCorrezioneAsync(client, praticaId, documentoIdPerTipo["busta-paga"], "NettoMensile", nettoCorretto,
            "Verifica manuale del cedolino: il netto dichiarato inizialmente era errato.");
        var esitoDopoPrimaCorrezione = await FabbricaTest.AttendiNuovoEsitoAsync(client, praticaId, esitoIniziale.EsecuzioneId, TimeSpan.FromSeconds(30));
        Assert.Equal(esecuzioneRicalcolo1, esitoDopoPrimaCorrezione.EsecuzioneId);
        Assert.Equal("bloccato", esitoDopoPrimaCorrezione.Classe); // atteso: i due netti non quadrano più finché non si corregge anche il certificato (mappatura F3.6: Rosso -> bloccato)

        var esecuzioneRicalcolo2 = await FabbricaTest.InviaCorrezioneAsync(client, praticaId, documentoIdPerTipo["certificato-stipendio-quota-cedibile"], "NettoMensileCertificato", nettoCorretto,
            "Stesso cedolino: il certificato deve riportare lo stesso netto della busta paga (cessioni in corso zero).");
        var esitoRicalcolato = await FabbricaTest.AttendiNuovoEsitoAsync(client, praticaId, esitoDopoPrimaCorrezione.EsecuzioneId, TimeSpan.FromSeconds(30));
        Assert.Equal(esecuzioneRicalcolo2, esitoRicalcolato.EsecuzioneId);

        var rataRicalcolata = EstraiEvidenza(esitoRicalcolato, "RataMassima");
        var erogabileRicalcolato = EstraiEvidenza(esitoRicalcolato, "ImportoErogabileStimato");
        Assert.True(rataRicalcolata is not null && erogabileRicalcolato is not null,
            $"evidenza mancante dopo ricalcolo — classe={esitoRicalcolato.Classe} titolo={esitoRicalcolato.Titolo} motivazione={esitoRicalcolato.Motivazione} evidenza=[{string.Join(", ", (esitoRicalcolato.Evidenza ?? []).Select(e => $"{e.Chiave}={e.Valore}"))}]");

        Assert.NotEqual(rataIniziale, rataRicalcolata);
        Assert.NotEqual(erogabileIniziale, erogabileRicalcolato);
        Assert.True(decimal.Parse(rataRicalcolata!, System.Globalization.CultureInfo.InvariantCulture) < decimal.Parse(rataIniziale!, System.Globalization.CultureInfo.InvariantCulture),
            $"un netto dimezzato deve dare una rata massima più bassa: prima={rataIniziale} dopo={rataRicalcolata}");
        Assert.True(decimal.Parse(erogabileRicalcolato!, System.Globalization.CultureInfo.InvariantCulture) < decimal.Parse(erogabileIniziale!, System.Globalization.CultureInfo.InvariantCulture),
            $"un netto dimezzato deve dare un erogabile più basso: prima={erogabileIniziale} dopo={erogabileRicalcolato}");

        // Criterio di accettazione esplicito: "zero chiamate al client LLM durante il ricalcolo" — qui
        // verificato strutturalmente (IEstrattoreFactory non è mai chiamato in un ricalcolo, il worker
        // usa RicalcoloDocumentExtractor), non solo "probabilmente non chiamato".
        Assert.Equal(chiamateEstrattorePrimaDelRicalcolo, fabbrica.ContatoreEstrattore.Chiamate);

        // Storico: originale, corretto, autore, data, motivazione — entrambe le correzioni, in ordine.
        var correzioni = await FabbricaTest.ElencaCorrezioniAsync(client, praticaId);
        Assert.Equal(2, correzioni.Count);

        var primaVoce = correzioni[0];
        Assert.Equal(documentoIdPerTipo["busta-paga"], primaVoce.DocumentoId);
        Assert.Equal("NettoMensile", primaVoce.NomeCampo);
        Assert.Equal("1528.5", primaVoce.ValoreOriginale);
        Assert.Equal(nettoCorretto, primaVoce.ValoreCorretto);
        Assert.Equal(ServerTestFactory.UtenteTenantA, primaVoce.Autore);
        Assert.Contains("cedolino", primaVoce.Motivazione, StringComparison.OrdinalIgnoreCase);

        var secondaVoce = correzioni[1];
        Assert.Equal(documentoIdPerTipo["certificato-stipendio-quota-cedibile"], secondaVoce.DocumentoId);
        Assert.Equal("NettoMensileCertificato", secondaVoce.NomeCampo);
        Assert.Equal("1528.5", secondaVoce.ValoreOriginale);
        Assert.Equal(nettoCorretto, secondaVoce.ValoreCorretto);
    }

    [Fact]
    public async Task Correzione_senza_motivazione_restituisce_422()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var fascicolo = FabbricaTest.LeggiFascicolo(fabbrica.RepoRoot, "01-pulito", "03-pensionato-pulito-bottigliero");
        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", fascicolo.Variante, fascicolo.DataIstruttoria);
        await FabbricaTest.CaricaDocumentiAsync(client, praticaId, fascicolo);
        await FabbricaTest.AvviaIstruttoriaAsync(client, praticaId);
        await FabbricaTest.AttendiEsitoAsync(client, praticaId, TimeSpan.FromSeconds(30));

        var risposta = await client.PostAsJsonAsync($"/api/v1/pratiche/{praticaId}/correzioni",
            new { documento_id = "documento-identita", campo = "Nome", valore = "X", motivazione = "" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, risposta.StatusCode);
        var corpo = await risposta.Content.ReadAsStringAsync();
        Assert.Contains("MOTIVAZIONE_OBBLIGATORIA", corpo);
    }

    [Fact]
    public async Task Correzione_su_pratica_in_bozza_restituisce_409()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", "dipendente-privato", DateOnly.FromDateTime(DateTime.UtcNow));

        var risposta = await client.PostAsJsonAsync($"/api/v1/pratiche/{praticaId}/correzioni",
            new { documento_id = "documento-identita", campo = "Nome", valore = "X", motivazione = "motivazione sufficientemente lunga" });

        Assert.Equal(HttpStatusCode.Conflict, risposta.StatusCode);
        var corpo = await risposta.Content.ReadAsStringAsync();
        Assert.Contains("PRATICA_NON_IN_REVISIONE", corpo);
    }

    [Fact]
    public async Task Correzione_su_pratica_di_un_altro_tenant_restituisce_404()
    {
        var clientA = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var clientB = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantB, ServerTestFactory.PasswordChiaro);
        var praticaId = await FabbricaTest.CreaPraticaAsync(clientA, "cqs", "dipendente-privato", DateOnly.FromDateTime(DateTime.UtcNow));

        var risposta = await clientB.PostAsJsonAsync($"/api/v1/pratiche/{praticaId}/correzioni",
            new { documento_id = "documento-identita", campo = "Nome", valore = "X", motivazione = "motivazione sufficientemente lunga" });

        Assert.Equal(HttpStatusCode.NotFound, risposta.StatusCode);
    }

    private static string? EstraiEvidenza(EsitoTest esito, string chiave) =>
        esito.Evidenza?.FirstOrDefault(e => e.Chiave == chiave)?.Valore;
}
