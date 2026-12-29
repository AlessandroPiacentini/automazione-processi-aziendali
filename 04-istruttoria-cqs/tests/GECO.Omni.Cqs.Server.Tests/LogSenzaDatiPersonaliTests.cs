using GECO.Omni.Cqs.Server.Tests.Infrastructure;
using Xunit;

namespace GECO.Omni.Cqs.Server.Tests;

/// <summary>Criterio di accettazione 4 (F3.2, ADR-14): "test che cattura i log di un'istruttoria e verifica l'assenza dei valori estratti e dei nominativi del fascicolo."</summary>
public sealed class LogSenzaDatiPersonaliTests(LoggingCapturingServerTestFactory fabbrica) : IClassFixture<LoggingCapturingServerTestFactory>
{
    // Valori reali del fascicolo di prova (data/demo_per_caso/01-pulito/01-pensionato-pulito-mezzetta/fascicolo.json)
    // — nessuno di questi deve comparire in nessun messaggio di log dell'istruttoria.
    private static readonly string[] ValoriVietati =
    [
        "Mezzetta", "Danilo", "MZZDNL44S28D612O",
    ];

    [Fact]
    public async Task I_log_dellistruttoria_non_contengono_valori_estratti_o_nominativi()
    {
        var client = await FabbricaTest.ClientAutenticatoAsync(fabbrica, LoggingCapturingServerTestFactory.Utente, LoggingCapturingServerTestFactory.Password);
        var fascicolo = FabbricaTest.LeggiFascicolo(fabbrica.RepoRoot, "01-pulito", "01-pensionato-pulito-mezzetta");

        var praticaId = await FabbricaTest.CreaPraticaAsync(client, "cqs", fascicolo.Variante, fascicolo.DataIstruttoria);
        await FabbricaTest.CaricaDocumentiAsync(client, praticaId, fascicolo);
        await FabbricaTest.AvviaIstruttoriaAsync(client, praticaId);
        await FabbricaTest.AttendiEsitoAsync(client, praticaId, TimeSpan.FromSeconds(30));

        var messaggi = fabbrica.Logger.MessaggiCatturati.ToList();
        Assert.NotEmpty(messaggi); // la prova ha senso solo se qualcosa è stato davvero registrato

        foreach (var valoreVietato in ValoriVietati)
        {
            var messaggioColpevole = messaggi.FirstOrDefault(m => m.Contains(valoreVietato, StringComparison.OrdinalIgnoreCase));
            Assert.True(messaggioColpevole is null, $"Un log contiene il valore vietato '{valoreVietato}': \"{messaggioColpevole}\"");
        }
    }
}
