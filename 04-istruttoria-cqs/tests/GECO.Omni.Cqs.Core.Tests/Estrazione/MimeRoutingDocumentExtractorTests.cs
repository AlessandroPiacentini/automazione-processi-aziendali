using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Cqs.Core.Tests.Fakes;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

/// <summary>R4 (§4.2): il router decide testo-vs-immagine dal nome file, un solo contratto <see cref="IDocumentExtractor"/> a valle.</summary>
public class MimeRoutingDocumentExtractorTests
{
    [Theory]
    [InlineData("busta.jpg")]
    [InlineData("busta.jpeg")]
    [InlineData("busta.png")]
    [InlineData("busta.webp")]
    [InlineData("BUSTA.JPG")] // case-insensitive
    public async Task Estensioni_immagine_instradano_al_percorso_visione(string nomeFile)
    {
        var testo = new FakeDocumentExtractor();
        var visione = new FakeDocumentExtractor();
        var router = new MimeRoutingDocumentExtractor(testo, visione);

        await router.EstraiCampiAsync(new MemoryStream(), TipoDocumento.BustaPaga, "doc-1", nomeFile);

        Assert.True(visione.Chiamato);
        Assert.False(testo.Chiamato);
    }

    [Theory]
    [InlineData("busta.pdf")]
    [InlineData("busta.docx")]
    [InlineData("busta.txt")]
    [InlineData("busta.md")]
    [InlineData(null)]
    public async Task Tutto_il_resto_instrada_al_percorso_testo(string? nomeFile)
    {
        var testo = new FakeDocumentExtractor();
        var visione = new FakeDocumentExtractor();
        var router = new MimeRoutingDocumentExtractor(testo, visione);

        await router.EstraiCampiAsync(new MemoryStream(), TipoDocumento.BustaPaga, "doc-2", nomeFile);

        Assert.True(testo.Chiamato);
        Assert.False(visione.Chiamato);
    }

    [Fact]
    public async Task Instrada_gli_stessi_parametri_allestrattore_scelto()
    {
        var campiAttesi = new[] { new CampoEstratto("CodiceFiscale", "RSSMRA80A01H501U", 0.9, "doc-3") };
        var visione = new FakeDocumentExtractor(campiAttesi);
        var router = new MimeRoutingDocumentExtractor(new FakeDocumentExtractor(), visione);

        var campi = await router.EstraiCampiAsync(new MemoryStream(), TipoDocumento.BustaPaga, "doc-3", "foto.jpg");

        Assert.Same(campiAttesi, campi);
    }
}
