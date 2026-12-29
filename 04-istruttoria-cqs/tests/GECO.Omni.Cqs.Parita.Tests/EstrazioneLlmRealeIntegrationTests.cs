using GECO.Omni.Istruttoria;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Istruttoria.Core.Motori;
using GECO.Omni.Memory;
using GECO.Omni.Memory.Documents.Parsers;
using GECO.Omni.Providers.ChatCompletions;
using GECO.Omni.Providers.OpenAi;
using Xunit;

namespace GECO.Omni.Cqs.Parita.Tests;

/// <summary>
/// Fase 4, criterio di accettazione: "parità verde con LLM reale". A differenza dei test di Fase 3
/// (estrattore stub, ground truth), qui l'estrazione avviene **davvero** tramite
/// <see cref="SchemaGuidedDefinizioneExtractor"/> (Istruttoria.Core) e viene confrontata con
/// <see cref="SchemaGuidedDocumentExtractor"/> (Cqs.Core) sullo stesso documento reale del corpus.
/// <c>[Trait("Category","Integration")]</c>, esclusa dal filtro di default
/// (<c>dotnet test --filter "Category!=Integration"</c>), stesso principio di
/// <c>CqsIstruttoreProfileIntegrationTests</c> (App.CqsDemo.Tests).
///
/// <b>Provider</b>: prova prima
/// <c>OPENAI_API_KEY</c> (OpenAI diretto); se assente, prova <c>LLM_API_KEY</c>/<c>OPENROUTER_API_KEY</c>
/// (OpenRouter, via <see cref="ChatCompletionsClient"/>) — utile quando l'account OpenAI configurato
/// nell'ambiente non ha credito residuo ma è disponibile una chiave OpenRouter (caso reale riscontrato
/// verificando questo stesso punto: l'account OpenAI di questo ambiente risulta a credito esaurito,
/// <c>HTTP 429 insufficient_quota</c>, confermato anche con una chiamata diretta a
/// <c>api.openai.com</c> fuori da questo test — un limite reale dell'account, non una configurazione
/// mancante). Nessuna chiave disponibile → no-op, non un fallimento del test.
/// </summary>
[Trait("Category", "Integration")]
public class EstrazioneLlmRealeIntegrationTests
{
    [Fact]
    public async Task Estrazione_generica_concorda_con_lestrazione_cablata_su_un_documento_reale()
    {
        IAiResponsesClient aiClient;
        if (Environment.GetEnvironmentVariable("OPENAI_API_KEY") is { Length: > 0 } openAiKey)
        {
            aiClient = new OpenAiResponsesClient(new OpenAiProviderOptions { ApiKey = openAiKey });
        }
        else if ((Environment.GetEnvironmentVariable("LLM_API_KEY") ?? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY")) is { Length: > 0 } openRouterKey)
        {
            aiClient = new ChatCompletionsClient(new ChatCompletionsProviderOptions
            {
                ApiKey = openRouterKey,
                Model = "openai/gpt-4.1-mini",
                BaseUrl = "https://openrouter.ai/api/v1",
            });
        }
        else
        {
            return; // Nessuna credenziale live disponibile: no-op, non un fallimento del test.
        }

        var parser = new CompositeDocumentParser([new PdfDocumentParser()]);

        var definizione = DefinizioniDiRepo.Carica("cqs").Definizione!;

        var percorsoDocumento = RepoRoot.Combina(
            "data", "cqs-demo", "corpus", "realistico", "cqs-corpus", "01-pensionato-pulito-mezzetta", "ObisM.pdf");

        var cablato = new SchemaGuidedDocumentExtractor(parser, aiClient);
        await using var contenutoCablato = File.OpenRead(percorsoDocumento);
        var campiCablati = await cablato.EstraiCampiAsync(contenutoCablato, TipoDocumento.ObisM, "obis-m-cablato", "ObisM.pdf");

        var generico = new SchemaGuidedDefinizioneExtractor(definizione, parser, aiClient);
        await using var contenutoGenerico = File.OpenRead(percorsoDocumento);
        var campiGenerici = await generico.EstraiCampiAsync(contenutoGenerico, "obis-m", "ObisM.pdf");

        var nettoCablato = campiCablati.FirstOrDefault(c => c.Nome == "NettoMensile")?.Valore;
        var nettoGenerico = campiGenerici.FirstOrDefault(c => c.Nome == "NettoMensile")?.Valore;

        Assert.NotNull(nettoCablato);
        Assert.NotNull(nettoGenerico);
        Assert.Equal(decimal.Parse(nettoCablato!, System.Globalization.CultureInfo.InvariantCulture),
            decimal.Parse(nettoGenerico!, System.Globalization.CultureInfo.InvariantCulture));
    }
}
