using System.Text.Json;
using GECO.Omni.Cqs.Server.Sicurezza;
using GECO.Omni.Cqs.Server.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace GECO.Omni.Cqs.Server.Tests;

/// <summary>F3.9 (ADR-15): un controllo esterno dichiarato attivo dalla definizione ma senza un provider configurato è "non_eseguito", mai taciuto.</summary>
public sealed class ControlliEsterniTests(ServerTestFactory fabbrica) : IClassFixture<ServerTestFactory>
{
    [Fact]
    public async Task Lesito_esportato_riporta_laml_come_non_eseguito_senza_un_provider_configurato()
    {
        // ServerTestFactory non configura alcun provider AML (Ambiente=poc di default, nessuna lista
        // PEP fittizia) — cqs.yaml dichiara aml.attivo:true, quindi il passo deve comparire esplicito.
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var fascicolo = FabbricaTest.LeggiFascicolo(fabbrica.RepoRoot, "01-pulito", "01-pensionato-pulito-mezzetta");
        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", fascicolo.Variante, fascicolo.DataIstruttoria);
        await FabbricaTest.CaricaDocumentiAsync(client, praticaId, fascicolo);
        await FabbricaTest.AvviaIstruttoriaAsync(client, praticaId);
        await FabbricaTest.AttendiEsitoAsync(client, praticaId, TimeSpan.FromSeconds(30));

        var risposta = await client.GetAsync($"/api/v1/pratiche/{praticaId}/esito");
        risposta.EnsureSuccessStatusCode();
        using var documento = JsonDocument.Parse(await risposta.Content.ReadAsStringAsync());

        var passoAml = documento.RootElement.GetProperty("passi").EnumerateArray()
            .FirstOrDefault(p => p.GetProperty("passo").GetString() == "aml");
        Assert.True(passoAml.ValueKind != JsonValueKind.Undefined, "nessuna voce 'aml' in passi[] — ADR-15 la vuole sempre presente quando aml.attivo è dichiarato");
        Assert.Equal("non_eseguito", passoAml.GetProperty("stato").GetString());
        Assert.Contains("provider", passoAml.GetProperty("motivo").GetString(), StringComparison.OrdinalIgnoreCase);

        var informazioni = documento.RootElement.GetProperty("esito").GetProperty("informazioni").EnumerateArray();
        Assert.Contains(informazioni, i => i.GetProperty("codice").GetString() == "Aml");
    }
}

/// <summary>
/// F3.9 (ADR-15): "Test di avvio con Ambiente=Poc e lista fittizia configurata → errore" — classe
/// SEPARATA da <see cref="ControlliEsterniTests"/> (non solo un altro <c>[Fact]</c> sulla stessa
/// fabbrica condivisa): questa fabbrica configura deliberatamente una combinazione che l'avvio deve
/// rifiutare, quindi non può essere la stessa istanza usata dagli altri test di questa classe.
/// </summary>
public sealed class ControlliEsterniAvvioRifiutatoTests
{
    [Fact]
    public async Task Lavvio_fallisce_con_Ambiente_Poc_e_la_lista_PEP_fittizia_configurata()
    {
        using var fabbrica = new FabbricaConPepFittiziaInPoc();
        // WebApplicationFactory costruisce l'host in modo lazy: la prima richiesta al server lo forza.
        // L'eccezione lanciata in Program.cs (prima di builder.Build()) risale attraverso l'invocazione
        // dell'host — verificata per tipo generico (Exception), non per un tipo/wrapper specifico
        // dell'host di test, che non fa parte del contratto di questo WP.
        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            var client = fabbrica.CreateClient();
            await client.GetAsync("/health/live");
        });
    }

    private sealed class FabbricaConPepFittiziaInPoc : WebApplicationFactory<Program>
    {
        public FabbricaConPepFittiziaInPoc()
        {
            var cartellaDati = Path.Combine(Path.GetTempPath(), $"cqs-server-test-poc-pep-{Guid.NewGuid():N}");
            Directory.CreateDirectory(cartellaDati);
            var hashPassword = PasswordHasherPoc.CalcolaHash("Password123!");

            Environment.SetEnvironmentVariable("GECOOmniServer__DbConnectionString", $"Data Source={Path.Combine(cartellaDati, "test.db")}");
            Environment.SetEnvironmentVariable("GECOOmniServer__ArchivioDocumenti", Path.Combine(cartellaDati, "archivio"));
            Environment.SetEnvironmentVariable("GECOOmniServer__EventiEsecuzioneDb", Path.Combine(cartellaDati, "eventi.db"));
            Environment.SetEnvironmentVariable("GECOOmniServer__AuditDb", Path.Combine(cartellaDati, "audit.db"));
            Environment.SetEnvironmentVariable("GECOOmniServer__Autenticazione__ChiaveFirmaJwt", "chiave-di-test-64-caratteri-non-usata-mai-in-produzione-01234567");

            // La combinazione che ADR-15 vuole rifiutata: ambiente diverso da Demo con la lista PEP fittizia attiva.
            Environment.SetEnvironmentVariable("GECOOmniServer__Ambiente", AmbienteValori.Poc);
            Environment.SetEnvironmentVariable("GECOOmniServer__Aml__PepFittiziaAttiva", "true");
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            // Le variabili d'ambiente sono globali al processo — senza ripulirle qui, ogni fabbrica
            // costruita DOPO questo test (in qualunque altra classe, stesso processo xUnit) erediterebbe
            // "Ambiente=poc + PEP fittizia attiva" e fallirebbe l'avvio anch'essa, per un motivo che
            // quel test non prevede.
            Environment.SetEnvironmentVariable("GECOOmniServer__Ambiente", null);
            Environment.SetEnvironmentVariable("GECOOmniServer__Aml__PepFittiziaAttiva", null);
        }
    }
}
