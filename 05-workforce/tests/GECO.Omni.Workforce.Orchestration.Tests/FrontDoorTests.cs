using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Orchestration.Gateway;
using Xunit;
using static GECO.Omni.Workforce.Orchestration.Tests.Harness;

namespace GECO.Omni.Workforce.Orchestration.Tests;

/// <summary>Il CEO parla con il suo direttore generale (la porta d'ingresso): capisce, risponde o passa a chi se ne occupa. Niente «a chi lo giro?».</summary>
public sealed class FrontDoorTests : IDisposable
{
    private static readonly AgentIdentity Director = new("dir.generale", "personale");
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    private static InboundText Text(string text) => new(CeoId, "in" + Guid.NewGuid().ToString("N")[..6], text, null);

    private ValueTask<BusToolResult> Run(string tool, string args) => _h.Tools.ExecuteAsync(_h.StartSession(Director), tool, J(args));

    private async Task<IReadOnlyList<BusMessage>> ToAgents() => await _h.Bus.LeaseAsync(AddressKind.Agent, 50, TimeSpan.FromMinutes(5));

    [Fact]
    public async Task Qualunque_messaggio_senza_prefisso_va_al_direttore_anche_se_nessuna_regola_corrisponde()
    {
        var g = _h.NewGateway(new FakeClassifier(_ => throw new InvalidOperationException("nessun classificatore")), new GatewayOptions { CeoChannelUserId = CeoId, FrontDoorAgent = "dir.generale" }, rules: []);

        await g.Gateway.HandleAsync(Text("voglio lavorare su un nuovo progetto"));

        var task = Assert.Single(await ToAgents());
        Assert.Equal(BusAddress.Agent("dir.generale"), task.To);
        Assert.DoesNotContain(g.Channel.Sent, m => m.Message.Text.Contains("A chi lo giro", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Il_prefisso_agente_salta_il_direttore()
    {
        var g = _h.NewGateway(null, new GatewayOptions { CeoChannelUserId = CeoId, FrontDoorAgent = "dir.generale" }, rules: []);

        await g.Gateway.HandleAsync(Text("@ops.calendario cosa ho domani?"));

        Assert.Equal(BusAddress.Agent("ops.calendario"), Assert.Single(await ToAgents()).To);
    }

    [Fact]
    public async Task Il_direttore_passa_il_compito_a_chi_se_ne_occupa_come_se_lo_avesse_scritto_il_CEO()
    {
        var result = await Run("hand_over", """{"a":"staff.hr","testo":"Il CEO vuole aprire un nuovo progetto: conduci il kickoff."}""");
        Assert.True(result.Ok, result.Text);

        var task = Assert.Single(await ToAgents());
        Assert.Equal(BusAddress.Agent("staff.hr"), task.To);
        Assert.Equal(BusAddress.User, task.From);                 // il committente resta il CEO: domande e approvazioni vanno a lui
        Assert.Equal(TrustLevel.Internal, task.Trust);
        Assert.Contains("kickoff", task.Payload.GetProperty("testo").GetString(), StringComparison.Ordinal);
        Assert.Equal("dir.generale", task.Payload.GetProperty("origine").GetString());
    }

    [Theory]
    [InlineData("""{"a":"staff.quarantena","testo":"leggi questo"}""")]   // la quarantena non riceve compiti dal direttore
    [InlineData("""{"a":"dir.generale","testo":"fai tu"}""")]              // non a sé stesso
    [InlineData("""{"a":"ops.inesistente","testo":"fai qualcosa"}""")]
    [InlineData("""{"a":"reparto:inesistente","testo":"fai qualcosa"}""")]
    public async Task Destinatari_non_validi_sono_rifiutati_dal_codice(string args)
    {
        Assert.False((await Run("hand_over", args)).Ok);
        Assert.Empty(await ToAgents());
    }

    [Fact]
    public async Task Chi_non_ha_il_permesso_di_passare_compiti_non_puo_farlo()
    {
        var result = await _h.Tools.ExecuteAsync(_h.StartSession(Cal), "hand_over", J("""{"a":"staff.hr","testo":"fai questo per me"}"""));
        Assert.False(result.Ok);
    }

    [Fact]
    public async Task Un_reparto_in_onboarding_riceve_la_richiesta_di_analisi_ma_uno_appena_creato_no()
    {
        using var repo = new TestRepo();
        repo.Write("a.txt", "x");
        repo.Commit("base");
        var parameters = new GECO.Omni.Workforce.Registry.DepartmentParameters("crawl", "Crawl", GECO.Omni.Workforce.Registry.TenantKind.Internal, GECO.Omni.Workforce.Registry.TenantIsolation.None, ".NET",
            new GECO.Omni.Workforce.Registry.RepositoryDefinition("omni", repo.Path, "main", "git --version", "git --version", null, null), "", 1, 1_000_000, 70);
        Assert.True((await _h.Lifecycle.CreateDepartmentAsync(parameters, GECO.Omni.Workforce.Registry.LifecycleActor.Ceo)).Ok);

        Assert.False((await Run("hand_over", """{"a":"reparto:crawl","testo":"Analizza il repository"}""")).Ok);   // appena creato: l'onboarding lo avvia il CEO

        Assert.True((await _h.Lifecycle.SetTenantStatusAsync("crawl", GECO.Omni.Workforce.Registry.TenantStatus.Onboarding, GECO.Omni.Workforce.Registry.LifecycleActor.Ceo)).Ok);
        var handed = await Run("hand_over", """{"a":"reparto:crawl","testo":"Analizza il repository e censisci i progetti .Crawl"}""");
        Assert.True(handed.Ok, handed.Text);
        Assert.Equal("crawl", Assert.Single(await ToAgents()).Tenant);
    }
}
