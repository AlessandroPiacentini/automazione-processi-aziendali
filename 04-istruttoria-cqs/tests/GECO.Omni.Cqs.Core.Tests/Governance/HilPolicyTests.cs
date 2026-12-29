using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

public class HilPolicyTests
{
    private static Pratica PraticaVuota(string id = "pratica-1") => new(id, "tenant-1", Platea.DipendentePrivato, []);

    [Fact]
    public void Nessun_dato_disponibile_non_genera_richieste()
    {
        var richieste = HilPolicy.Valuta(PraticaVuota());

        Assert.Empty(richieste);
    }

    [Fact]
    public void Match_aml_genera_richiesta_sul_punto_esito_aml()
    {
        var aml = new AmlScreeningResult(Match: true, MotivoMatch: "PEP di test.", Livello: LivelloRischio.Alto);

        var richieste = HilPolicy.Valuta(PraticaVuota(), aml: aml);

        var richiesta = Assert.Single(richieste);
        Assert.Equal(PuntoHil.EsitoAml, richiesta.Punto);
        Assert.Contains("Alto", richiesta.Motivo);
    }

    [Fact]
    public void Nessun_match_aml_non_genera_richiesta()
    {
        var aml = new AmlScreeningResult(Match: false, MotivoMatch: null, Livello: LivelloRischio.Basso);

        var richieste = HilPolicy.Valuta(PraticaVuota(), aml: aml);

        Assert.Empty(richieste);
    }

    [Fact]
    public void Quota_calcolata_richiede_sempre_approvazione_sul_merito()
    {
        var quota = new QuotaCedibileResult(320m, 7680m, 0m, 320m, false, null, [], []);

        var richieste = HilPolicy.Valuta(PraticaVuota(), quota: quota);

        var richiesta = Assert.Single(richieste);
        Assert.Equal(PuntoHil.MeritoCredito, richiesta.Punto);
    }

    [Fact]
    public void Pratica_incompleta_richiede_approvazione_prima_dellinvio_integrazione()
    {
        var completezza = new CompletezzaResult(false, [TipoDocumento.BustaPaga], [], "Manca la busta paga.");

        var richieste = HilPolicy.Valuta(PraticaVuota(), completezza: completezza);

        var richiesta = Assert.Single(richieste);
        Assert.Equal(PuntoHil.InvioRichiestaIntegrazione, richiesta.Punto);
        Assert.Equal("Manca la busta paga.", richiesta.TestoDomanda);
    }

    [Fact]
    public void Pratica_completa_non_richiede_approvazione_per_lintegrazione()
    {
        var completezza = new CompletezzaResult(true, [], [], "");

        var richieste = HilPolicy.Valuta(PraticaVuota(), completezza: completezza);

        Assert.Empty(richieste);
    }

    [Fact]
    public void Campo_marcato_da_verificare_genera_richiesta_per_ogni_campo()
    {
        var documento = new DocumentoPratica("doc-1", TipoDocumento.BustaPaga, "busta.pdf", "pdf",
        [
            new CampoEstratto("NettoMensile", "1600.00", 0.95, "doc-1"),
            new CampoEstratto("Qualifica", "Impiegato", 0.4, "doc-1", "Da verificare: confidence sotto soglia."),
        ]);
        var pratica = new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato, [documento]);

        var richieste = HilPolicy.Valuta(pratica);

        var richiesta = Assert.Single(richieste);
        Assert.Equal(PuntoHil.CampoBassaConfidence, richiesta.Punto);
        Assert.Contains("Qualifica", richiesta.Motivo);
    }

    [Fact]
    public void Tutti_i_punti_insieme_producono_una_richiesta_ciascuno()
    {
        var documento = new DocumentoPratica("doc-1", TipoDocumento.BustaPaga, "busta.pdf", "pdf",
        [
            new CampoEstratto("Qualifica", "Impiegato", 0.3, "doc-1", "Da verificare: confidence sotto soglia."),
        ]);
        var pratica = new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato, [documento]);
        var aml = new AmlScreeningResult(true, "PEP di test.", LivelloRischio.Alto);
        var quota = new QuotaCedibileResult(320m, 7680m, 0m, 320m, false, null, [], []);
        var completezza = new CompletezzaResult(false, [TipoDocumento.CertificazioneUnica], [], "Manca la CU.");

        var richieste = HilPolicy.Valuta(pratica, aml, quota, completezza);

        Assert.Equal(4, richieste.Count);
        Assert.Contains(richieste, r => r.Punto == PuntoHil.EsitoAml);
        Assert.Contains(richieste, r => r.Punto == PuntoHil.MeritoCredito);
        Assert.Contains(richieste, r => r.Punto == PuntoHil.InvioRichiestaIntegrazione);
        Assert.Contains(richieste, r => r.Punto == PuntoHil.CampoBassaConfidence);
    }
}
