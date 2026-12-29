using GECO.Omni.Audit;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

public class CqsAuditTrailTests : IDisposable
{
    private readonly HashChainedAuditLog _auditLog = new(new AuditOptions { ConnectionString = "Data Source=:memory:" });

    public void Dispose() => _auditLog.Dispose();

    private CqsAuditTrail CreaTrail() => new(_auditLog);

    [Fact]
    public async Task Ricostruisci_pratica_restituisce_solo_gli_eventi_di_quella_pratica_in_ordine_cronologico()
    {
        var trail = CreaTrail();
        var documento = new DocumentoPratica("doc-1", TipoDocumento.BustaPaga, "busta.pdf", "pdf", []);
        var campo = new CampoEstratto("NettoMensile", "1600.00", 0.95, "doc-1");

        await trail.RegistraChiamataToolAsync("pratica-1", "verifica_completezza", "cqs-istruttore", "Success");
        await trail.RegistraEstrazioneAsync("pratica-1", documento, campo, "cqs-istruttore");
        await trail.RegistraVerdettoJudgeAsync("pratica-1", "cqs-coerenza-documentale", "Pass", "cqs-istruttore");
        await trail.RegistraApprovazioneUmanaAsync("pratica-1", PuntoHil.MeritoCredito, "mario.rossi@example.com", approvato: true);

        // rumore: eventi di un'altra pratica, non devono comparire nella ricostruzione
        await trail.RegistraChiamataToolAsync("pratica-2", "verifica_completezza", "cqs-istruttore", "Success");

        var cronologia = await trail.RicostruisciPraticaAsync("pratica-1");

        Assert.Equal(4, cronologia.Count);
        Assert.Equal("tool:verifica_completezza", cronologia[0].Action);
        Assert.Equal("estrazione_campo", cronologia[1].Action);
        Assert.Equal("verdetto_judge:cqs-coerenza-documentale", cronologia[2].Action);
        Assert.Equal("approvazione_umana:MeritoCredito", cronologia[3].Action);
        Assert.Equal("Approvato", cronologia[3].Outcome);
        Assert.All(cronologia, e => Assert.StartsWith("pratica:pratica-1", e.Target));
    }

    [Fact]
    public async Task Estrazione_di_campo_non_trovato_registra_esito_non_trovato()
    {
        var trail = CreaTrail();
        var documento = new DocumentoPratica("doc-1", TipoDocumento.BustaPaga, "busta.pdf", "pdf", []);
        var campoAssente = new CampoEstratto("CessioniODelegheInCorso", null, 0.0, "doc-1");

        await trail.RegistraEstrazioneAsync("pratica-1", documento, campoAssente, "cqs-istruttore");

        var cronologia = await trail.RicostruisciPraticaAsync("pratica-1");

        Assert.Equal("NonTrovato", Assert.Single(cronologia).Outcome);
    }

    [Fact]
    public async Task Catena_hash_e_verificabile_dopo_piu_scritture()
    {
        var trail = CreaTrail();

        await trail.RegistraChiamataToolAsync("pratica-1", "verifica_completezza", "cqs-istruttore", "Success");
        await trail.RegistraChiamataToolAsync("pratica-1", "calcola_quota_cedibile", "cqs-istruttore", "Success");

        Assert.True(await _auditLog.VerifyIntegrityAsync());
    }

    [Fact]
    public async Task Pratica_senza_eventi_ricostruisce_una_cronologia_vuota()
    {
        var trail = CreaTrail();

        var cronologia = await trail.RicostruisciPraticaAsync("pratica-inesistente");

        Assert.Empty(cronologia);
    }
}
