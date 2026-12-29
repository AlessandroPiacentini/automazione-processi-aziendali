using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

public class FascicoloBuilderTests
{
    private static readonly FascicoloBuilder Builder = new();

    private static DocumentoPratica Documento(string id, TipoDocumento tipo, params CampoEstratto[] campi) =>
        new(id, tipo, $"{id}.pdf", "pdf", campi);

    [Theory]
    [InlineData(Platea.DipendentePrivato, "privato")]
    [InlineData(Platea.DipendentePubblicoNoiPA, "noipa")]
    [InlineData(Platea.PensionatoInps, "inps")]
    public async Task Fascicolo_generato_per_ciascuna_delle_tre_code(Platea platea, string codaAttesa)
    {
        var pratica = new Pratica("pratica-1", "tenant-1", platea,
            [Documento("doc-1", TipoDocumento.DocumentoIdentita, new CampoEstratto("CodiceFiscale", "RSSMRA80A01H501U", 0.95, "doc-1"))]);

        var risultato = await Builder.GeneraAsync(pratica);

        Assert.Equal("pratica-1", risultato.PraticaId);
        Assert.Equal(codaAttesa, risultato.Coda);
        Assert.Equal(["doc-1"], risultato.DocumentiInclusi);
        Assert.Contains("CodiceFiscale", risultato.ContenutoJson);
        Assert.Contains("RSSMRA80A01H501U", risultato.ContenutoJson);
    }

    [Fact]
    public async Task Contenuto_json_include_tutti_i_documenti_e_i_loro_campi()
    {
        var pratica = new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato,
        [
            Documento("doc-cu", TipoDocumento.CertificazioneUnica, new CampoEstratto("NettoMensile", "1600.00", 0.95, "doc-cu")),
            Documento("doc-busta", TipoDocumento.BustaPaga, new CampoEstratto("NettoMensile", "1600.00", 0.9, "doc-busta")),
        ]);

        var risultato = await Builder.GeneraAsync(pratica);

        Assert.Equal(2, risultato.DocumentiInclusi.Count);
        Assert.Contains("doc-cu", risultato.ContenutoJson);
        Assert.Contains("doc-busta", risultato.ContenutoJson);
    }

    [Fact]
    public async Task Pratica_senza_documenti_produce_comunque_un_fascicolo_valido()
    {
        var pratica = new Pratica("pratica-vuota", "tenant-1", Platea.PensionatoInps, []);

        var risultato = await Builder.GeneraAsync(pratica);

        Assert.Empty(risultato.DocumentiInclusi);
        Assert.Equal("inps", risultato.Coda);
    }
}
