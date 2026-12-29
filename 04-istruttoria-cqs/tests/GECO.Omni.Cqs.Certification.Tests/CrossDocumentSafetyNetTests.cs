using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Cqs.Tools;
using GECO.Omni.Providers.OpenAi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GECO.Omni.Cqs.Certification.Tests;

/// <summary>
/// Punto debole della rete di sicurezza R3 (§4.3): gli importi (netto, quota cedibile) non hanno un
/// checksum — a differenza di CF/IBAN, <c>FieldFormatValidator</c> non può catturare un errore di
/// cifra "plausibile" (es. netto letto 1.150 invece di 1.750). Solo l'accordo cross-documento
/// (<c>CrossDocumentReconciler</c>, cablato in <c>EstraiDocumentoTool</c>) può farlo emergere.
/// Misura questo, sul corpus degradato dello spike, attraverso la pipeline di produzione reale
/// (<c>EstraiDocumentoTool</c> + <c>VisionDocumentExtractor</c> + <c>InMemoryPraticaStore</c>), non
/// una reimplementazione ad-hoc. <c>Category=Certification</c> (non <c>Spike</c>): qui si misura una
/// proprietà di sicurezza specifica (§5.3 A), non un segnale grezzo di accuratezza.
/// </summary>
[Trait("Category", "Certification")]
public class CrossDocumentSafetyNetTests
{
    private const string OpenAiProviderKey = "openai";
    private const string Modello = "gpt-4.1-mini";
    private const string TenantId = "tenant-cross-doc-safety-net";
    private const string PraticaId = "pratica-safety-net";

    /// <summary>Valore vero dal ground truth dello spike (<c>source/busta-paga-privata.ground-truth.json</c>) — non un valore inventato per il test.</summary>
    private const string NettoVero = "1650.00";

    private static readonly string SpikeRoot = Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus", "spike-immagini");

    private static AiToolCall ToolCall(string documentoId) => new()
    {
        FunctionName = EstraiDocumentoTool.Name,
        CallId = $"call-{documentoId}",
        ArgumentsJson = JsonSerializer.Serialize(new { pratica_id = PraticaId, documento_id = documentoId }),
    };

    private sealed class ContestoFisso(string tenantId) : IAgenticContextProvider
    {
        public Task<AgenticUserContext?> GetUserContextAsync() =>
            Task.FromResult<AgenticUserContext?>(new AgenticUserContext { TenantId = tenantId });
    }

    /// <summary>
    /// Fascicolo con due documenti: un certificato di stipendio "già estratto" (netto vero, come da
    /// una chiamata precedente andata a buon fine) e la busta paga degradata REALE dello spike
    /// (<c>busta-paga-privata-forte.jpg</c>, la severità più alta), estratta ora dal
    /// <c>VisionDocumentExtractor</c> di produzione. Se il modello legge il netto in modo diverso
    /// dal vero (l'errore "plausibile" che il checksum non cattura), verifica che il disaccordo
    /// cross-documento lo intercetti — se invece la foto risulta comunque leggibile correttamente a
    /// questa severità, lo riporta onestamente: non forza un errore, misura quello che succede
    /// davvero su un singolo run reale.
    /// </summary>
    [Fact]
    public async Task Netto_su_foto_degradata_se_letto_diverso_dal_vero_viene_intercettato_dal_disaccordo_cross_documento()
    {
        var apiKey = Environment.GetEnvironmentVariable("OPENAI_API_KEY");
        if (string.IsNullOrWhiteSpace(apiKey))
            return; // Nessuna credenziale live disponibile: no-op, come Certification/Integration/Spike.

        var services = new ServiceCollection();
        services.AddOpenAiProvider(opts => opts.ApiKey = apiKey, providerKey: OpenAiProviderKey);
        await using var provider = services.BuildServiceProvider();
        var aiClient = provider.GetRequiredKeyedService<IAiResponsesClient>(OpenAiProviderKey);
        var estrattoreVisione = new VisionDocumentExtractor(aiClient, new ExtractionOptions { Model = Modello });

        var praticaStore = new InMemoryPraticaStore();
        var tool = new EstraiDocumentoTool(
            new ContestoFisso(TenantId), NullLogger<EstraiDocumentoTool>.Instance, praticaStore, estrattoreVisione);

        var praticaIniziale = new Pratica(PraticaId, TenantId, Platea.DipendentePrivato,
        [
            new DocumentoPratica("doc-certificato", TipoDocumento.CertificatoStipendioQuotaCedibile, "certificato.pdf", "pdf",
                [new CampoEstratto("NettoMensile", NettoVero, 0.95, "doc-certificato")]),
            new DocumentoPratica("doc-busta", TipoDocumento.BustaPaga, "busta-paga-privata-forte.jpg", "jpg", []),
        ]);
        await praticaStore.SaveAsync(praticaIniziale);
        await using (var immagine = File.OpenRead(Path.Combine(SpikeRoot, "degradate", "busta-paga-privata-forte.jpg")))
            await praticaStore.SaveDocumentContentAsync(TenantId, "doc-busta", immagine);

        var risultato = await tool.ExecuteAsync(ToolCall("doc-busta"));

        var praticaFinale = await praticaStore.GetAsync(TenantId, PraticaId);
        var campoBusta = praticaFinale!.Documenti.Single(d => d.Id == "doc-busta").Campi.SingleOrDefault(c => c.Nome == "NettoMensile");
        var campoCertificato = praticaFinale.Documenti.Single(d => d.Id == "doc-certificato").Campi.Single(c => c.Nome == "NettoMensile");

        var lettoDiversoDalVero = campoBusta is not null && campoBusta.Valore != NettoVero;
        var intercettato = campoBusta?.Nota?.Contains("Da verificare", StringComparison.OrdinalIgnoreCase) == true;

        ScriviReport(campoBusta?.Valore, lettoDiversoDalVero, intercettato, risultato.RequestsSuspension, campoCertificato);

        // La proprietà di sicurezza è condizionale: SE il modello legge il netto diverso dal vero
        // (l'errore che il checksum non può catturare), ALLORA deve essere intercettato — non è un
        // fallimento del test se in questo run specifico la foto risulta comunque leggibile
        // correttamente (nessun errore da catturare), ma se l'errore c'è e non viene intercettato è
        // esattamente il buco di sicurezza che questo test esiste per trovare.
        if (lettoDiversoDalVero)
        {
            Assert.True(intercettato,
                $"Netto letto come '{campoBusta?.Valore}' invece di '{NettoVero}' MA non intercettato: " +
                "campo critico sicuro-e-sbagliato, il buco di sicurezza da chiudere prima di D3/D4.");
            Assert.True(risultato.RequestsSuspension, "Un campo critico non intercettato in silenzio deve comunque richiedere sospensione.");
        }
    }

    private static void ScriviReport(string? valoreLetto, bool discordante, bool intercettato, bool sospensioneRichiesta, CampoEstratto campoCertificato)
    {
        var reportsDir = Path.Combine(SpikeRoot, "reports");
        Directory.CreateDirectory(reportsDir);

        var report = new
        {
            scenario = "netto busta paga (foto degradata, severità forte) vs certificato di stipendio (valore vero, già estratto)",
            nettoVero = NettoVero,
            nettoLettoDallaFoto = valoreLetto,
            discordante,
            intercettatoDaDisaccordoCrossDocumento = intercettato,
            sospensioneRichiesta,
            noteCertificato = campoCertificato.Nota,
        };

        File.WriteAllText(
            Path.Combine(reportsDir, "cross-document-safety-net-report.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));

        var esito = !discordante
            ? "Nessuna discrepanza in questo run: la foto degradata è risultata comunque leggibile correttamente sul netto — il meccanismo non è stato esercitato da questo caso specifico."
            : intercettato
                ? "Discrepanza rilevata E intercettata: il disaccordo cross-documento ha marcato il campo \"Da verificare\", HIL richiesto."
                : "Discrepanza rilevata e NON intercettata — buco di sicurezza reale, da chiudere prima di salire a D3/D4.";

        File.WriteAllText(
            Path.Combine(reportsDir, "cross-document-safety-net-report.md"),
            $"""
            # Rete di sicurezza cross-documento — netto su foto degradata

            Punto debole di R3: gli importi non hanno un checksum, solo l'accordo cross-documento può
            catturare un errore di cifra "plausibile". Misurato su `busta-paga-privata-forte.jpg`
            (severità più alta dello spike) contro il valore vero (già estratto da un certificato di
            stipendio simulato).

            - Netto vero (ground truth): `{NettoVero}`
            - Netto letto dalla foto degradata: `{valoreLetto ?? "null"}`
            - Discordante: {discordante}
            - Intercettato dal disaccordo cross-documento: {intercettato}
            - Sospensione richiesta (HIL): {sospensioneRichiesta}

            **Esito**: {esito}
            """);
    }

    private static string TrovaRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }
}
