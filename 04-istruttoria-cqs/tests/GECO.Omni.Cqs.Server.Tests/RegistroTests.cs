using System.Net.Http.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Cqs.Server.Tests.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace GECO.Omni.Cqs.Server.Tests;

// Il server serializza in snake_case (Program.cs, JsonNamingPolicy.SnakeCaseLower) — senza questi
// [JsonPropertyName] il deserializzatore di default (case-insensitive ma "pratica_id" non è
// "PraticaId" a prescindere dal case) lascerebbe IntegritaVerificata sempre a `false` per default,
// non perché la verifica sia davvero fallita: stesso pattern già usato da tutti gli altri DTO di test
// in FabbricaTest.cs.
internal sealed record VoceRegistroTest(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("data")] DateTime Data,
    [property: JsonPropertyName("autore")] string Autore,
    [property: JsonPropertyName("azione")] string Azione,
    [property: JsonPropertyName("bersaglio")] string Bersaglio,
    [property: JsonPropertyName("esito")] string Esito);

internal sealed record RegistroPraticaTest(
    [property: JsonPropertyName("pratica_id")] string PraticaId,
    [property: JsonPropertyName("integrita_verificata")] bool IntegritaVerificata,
    [property: JsonPropertyName("voci")] List<VoceRegistroTest> Voci);

/// <summary>F3.5 (ADR-06/ADR-07): registro di tracciabilità hash-chain per pratica, impronta di configurazione.</summary>
public sealed class RegistroTests(ServerTestFactory fabbrica) : IClassFixture<ServerTestFactory>
{
    // Valori reali del fascicolo di prova (data/demo_per_caso/01-pulito/01-pensionato-pulito-mezzetta/fascicolo.json)
    // — stesso principio di LogSenzaDatiPersonaliTests (ADR-14): nessuno di questi deve MAI comparire nel registro.
    private static readonly string[] ValoriVietati = ["Mezzetta", "Danilo", "MZZDNL44S28D612O"];

    [Fact]
    public async Task Il_registro_ha_una_voce_per_esecuzione_impronta_passo_e_conclusione_senza_alcun_valore_estratto()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var fascicolo = FabbricaTest.LeggiFascicolo(fabbrica.RepoRoot, "01-pulito", "01-pensionato-pulito-mezzetta");

        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", fascicolo.Variante, fascicolo.DataIstruttoria);
        await FabbricaTest.CaricaDocumentiAsync(client, praticaId, fascicolo);
        await FabbricaTest.AvviaIstruttoriaAsync(client, praticaId);
        await FabbricaTest.AttendiEsitoAsync(client, praticaId, TimeSpan.FromSeconds(30));

        var registro = await OttieniRegistroAsync(client, praticaId);

        Assert.True(registro.IntegritaVerificata);
        Assert.NotEmpty(registro.Voci);
        Assert.Contains(registro.Voci, v => v.Azione == "esecuzione:avviata");
        Assert.Contains(registro.Voci, v => v.Azione == "esecuzione:impronta_configurazione");
        Assert.Contains(registro.Voci, v => v.Azione.StartsWith("esecuzione:passo:", StringComparison.Ordinal));
        Assert.Contains(registro.Voci, v => v.Azione == "esecuzione:conclusa" && v.Esito == "Verde"); // esiti-attesi.json, "01-pulito": successo

        // Nessuna voce del registro — bersaglio, esito, autore — contiene un valore reale del fascicolo.
        foreach (var voce in registro.Voci)
        {
            foreach (var valoreVietato in ValoriVietati)
            {
                Assert.DoesNotContain(valoreVietato, voce.Bersaglio, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(valoreVietato, voce.Esito, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(valoreVietato, voce.Azione, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    internal static async Task<RegistroPraticaTest> OttieniRegistroAsync(HttpClient client, string praticaId)
    {
        var risposta = await client.GetAsync($"/api/v1/pratiche/{praticaId}/registro");
        risposta.EnsureSuccessStatusCode();
        return (await risposta.Content.ReadFromJsonAsync<RegistroPraticaTest>())!;
    }
}

/// <summary>
/// Classe SEPARATA da <see cref="RegistroTests"/> (non un solo <see cref="IClassFixture{T}"/> con più
/// <c>[Fact]</c>): la catena hash di <c>HashChainedAuditLog</c> è UNICA per l'intero processo/file
/// (ADR-06 — <see cref="GECO.Omni.Cqs.Server.Registro.RegistroPraticaTrail.VerificaIntegritaAsync"/>
/// verifica l'intera catena, non solo le voci di una pratica). Se questo test condividesse la fabbrica
/// con un altro che scrive voci VALIDE, l'ordine non deterministico dei <c>[Fact]</c> di xUnit potrebbe
/// far "avvelenare" per sempre — dalla manomissione di questo test — la verifica di QUALSIASI altra
/// pratica letta più tardi sulla stessa fabbrica: non un bug del prodotto (la catena unica è per
/// design), un requisito di isolamento del test stesso.
/// </summary>
public sealed class RegistroManomissioneTests(ServerTestFactory fabbrica) : IClassFixture<ServerTestFactory>
{
    [Fact]
    public async Task Alterare_a_mano_una_riga_del_registro_fa_fallire_la_verifica_di_integrita()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, ServerTestFactory.UtenteTenantA, ServerTestFactory.PasswordChiaro);
        var fascicolo = FabbricaTest.LeggiFascicolo(fabbrica.RepoRoot, "01-pulito", "03-pensionato-pulito-bottigliero");
        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", fascicolo.Variante, fascicolo.DataIstruttoria);
        await FabbricaTest.CaricaDocumentiAsync(client, praticaId, fascicolo);
        await FabbricaTest.AvviaIstruttoriaAsync(client, praticaId);
        await FabbricaTest.AttendiEsitoAsync(client, praticaId, TimeSpan.FromSeconds(30));

        var primaDellalterazione = await RegistroTests.OttieniRegistroAsync(client, praticaId);
        Assert.True(primaDellalterazione.IntegritaVerificata);
        Assert.NotEmpty(primaDellalterazione.Voci);

        // Alterazione a mano, direttamente sul file SQLite del registro (criterio di accettazione F3.5) —
        // non attraverso l'API (che non espone alcuna scrittura sul registro, per costruzione: è
        // append-only, ADR-06).
        var percorsoAuditDb = Path.Combine(fabbrica.CartellaDati, "audit.db");
        await using (var connessione = new SqliteConnection($"Data Source={percorsoAuditDb}"))
        {
            await connessione.OpenAsync();
            var comando = connessione.CreateCommand();
            comando.CommandText = "UPDATE audit_events SET outcome = 'MANOMESSO' WHERE seq = (SELECT MIN(seq) FROM audit_events)";
            var righeAlterate = await comando.ExecuteNonQueryAsync();
            Assert.Equal(1, righeAlterate); // la prova ha senso solo se una riga è stata davvero alterata
        }

        var dopoLalterazione = await RegistroTests.OttieniRegistroAsync(client, praticaId);
        Assert.False(dopoLalterazione.IntegritaVerificata);
    }
}
