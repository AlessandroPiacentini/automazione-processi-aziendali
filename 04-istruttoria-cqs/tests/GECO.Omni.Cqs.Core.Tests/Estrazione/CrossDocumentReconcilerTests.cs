using GECO.Omni.Cqs;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

public class CrossDocumentReconcilerTests
{
    private static DocumentoPratica Documento(string id, TipoDocumento tipo, params CampoEstratto[] campi) =>
        new(id, tipo, $"{id}.pdf", "pdf", campi);

    [Fact]
    public void Valori_concordanti_entro_tolleranza_non_segnalano_incongruenze()
    {
        var documenti = new[]
        {
            Documento("doc-cu", TipoDocumento.CertificazioneUnica, new CampoEstratto("NettoMensile", "1600.00", 0.9, "doc-cu")),
            Documento("doc-busta", TipoDocumento.BustaPaga, new CampoEstratto("NettoMensile", "1610.00", 0.9, "doc-busta")),
        };

        var incongruenze = CrossDocumentReconciler.Confronta(documenti, "NettoMensile");

        Assert.Empty(incongruenze);
    }

    [Fact]
    public void Valori_incoerenti_oltre_tolleranza_segnalano_incongruenza()
    {
        // caso 5 della galleria: reddito CU che non torna con la busta paga
        var documenti = new[]
        {
            Documento("doc-cu", TipoDocumento.CertificazioneUnica, new CampoEstratto("NettoMensile", "1600.00", 0.9, "doc-cu")),
            Documento("doc-busta", TipoDocumento.BustaPaga, new CampoEstratto("NettoMensile", "1200.00", 0.9, "doc-busta")),
        };

        var incongruenze = CrossDocumentReconciler.Confronta(documenti, "NettoMensile");

        Assert.Single(incongruenze);
        Assert.Contains("NettoMensile", incongruenze[0]);
        Assert.Contains("CertificazioneUnica", incongruenze[0]);
        Assert.Contains("BustaPaga", incongruenze[0]);
    }

    [Fact]
    public void Un_solo_documento_con_il_campo_non_produce_confronto()
    {
        var documenti = new[]
        {
            Documento("doc-cu", TipoDocumento.CertificazioneUnica, new CampoEstratto("NettoMensile", "1600.00", 0.9, "doc-cu")),
        };

        var incongruenze = CrossDocumentReconciler.Confronta(documenti, "NettoMensile");

        Assert.Empty(incongruenze);
    }

    [Fact]
    public void Campi_non_numerici_vengono_ignorati()
    {
        var documenti = new[]
        {
            Documento("doc-a", TipoDocumento.BustaPaga, new CampoEstratto("Qualifica", "Impiegato", 0.9, "doc-a")),
            Documento("doc-b", TipoDocumento.CertificazioneUnica, new CampoEstratto("Qualifica", "Operaio", 0.9, "doc-b")),
        };

        var incongruenze = CrossDocumentReconciler.Confronta(documenti, "Qualifica");

        Assert.Empty(incongruenze);
    }

    /// <summary>R3 punto 3: la versione strutturata deve esporre i due <see cref="CampoEstratto"/> e i due documenti coinvolti, non solo il messaggio — è quello che <c>EstraiDocumentoTool</c> usa per abbassare la confidence dei campi giusti.</summary>
    [Fact]
    public void ConfrontaStrutturato_espone_i_campi_e_i_documenti_coinvolti_nellincongruenza()
    {
        var campoCu = new CampoEstratto("NettoMensile", "1750.00", 0.9, "doc-cu");
        var campoBusta = new CampoEstratto("NettoMensile", "1150.00", 0.9, "doc-busta");
        var documenti = new[]
        {
            Documento("doc-cu", TipoDocumento.CertificazioneUnica, campoCu),
            Documento("doc-busta", TipoDocumento.BustaPaga, campoBusta),
        };

        var incongruenze = CrossDocumentReconciler.ConfrontaStrutturato(documenti, "NettoMensile");

        var incongruenza = Assert.Single(incongruenze);
        Assert.Equal("NettoMensile", incongruenza.NomeCampo);
        Assert.Equal("doc-cu", incongruenza.DocumentoIdRiferimento);
        Assert.Equal(campoCu, incongruenza.CampoRiferimento);
        Assert.Equal("doc-busta", incongruenza.DocumentoIdConfronto);
        Assert.Equal(campoBusta, incongruenza.CampoConfronto);
        Assert.True(incongruenza.ScostamentoRelativo > 0.05m);
    }
}
