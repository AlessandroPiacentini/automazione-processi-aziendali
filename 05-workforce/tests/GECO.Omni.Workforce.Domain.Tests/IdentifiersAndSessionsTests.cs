using GECO.Omni.Workforce.Domain;
using Xunit;

namespace GECO.Omni.Workforce.Domain.Tests;

public sealed class IdentifiersAndSessionsTests
{
    [Theory]
    [InlineData("ops.calendario")]
    [InlineData("cons.cliente-beta.developer-1")]
    [InlineData("staff.hr")]
    public void Gli_id_di_agente_del_manifest_sono_validi(string id) => Assert.True(Identifiers.IsValidAgentId(id));

    [Theory]
    [InlineData("calendario")]
    [InlineData("Ops.Calendario")]
    [InlineData("ops..calendario")]
    [InlineData("ops.calendario.")]
    [InlineData("ops calendario")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("ops.calendario\n")]
    public void Gli_id_di_agente_malformati_sono_rifiutati(string? id) => Assert.False(Identifiers.IsValidAgentId(id));

    [Theory]
    [InlineData("personale")]
    [InlineData("cliente-beta")]
    public void Gli_id_di_tenant_validi(string id) => Assert.True(Identifiers.IsValidTenantId(id));

    [Theory]
    [InlineData("cliente.beta")]
    [InlineData("-cliente")]
    [InlineData("Cliente")]
    [InlineData("../altro")]
    [InlineData("")]
    public void Gli_id_di_tenant_malformati_sono_rifiutati(string id) => Assert.False(Identifiers.IsValidTenantId(id));

    [Fact]
    public void Identity_rifiuta_un_tenant_che_esce_dalla_cartella()
    {
        Assert.Throws<ArgumentException>(() => Identifiers.Identity("ops.calendario", "../cliente-beta"));
    }

    private static AgentSession Session(Guid id, string agent = "ops.calendario", string? token = null) =>
        new(id, new AgentIdentity(agent, "personale"), "trc_1", "spn_1", "thr_1", TrustLevel.Internal, token ?? InMemoryAgentSessionRegistry.NewBusToken());

    [Fact]
    public void Una_sessione_sconosciuta_non_ha_identita()
    {
        var registry = new InMemoryAgentSessionRegistry();
        Assert.Null(registry.Resolve(Guid.NewGuid()));
        Assert.Null(registry.ResolveByToken("non-registrato"));
        Assert.Null(registry.ResolveByToken(null));
        Assert.Null(registry.ResolveByToken(""));
    }

    [Fact]
    public void Una_sessione_registrata_risolve_per_id_e_per_token_e_dopo_la_rimozione_non_piu()
    {
        var registry = new InMemoryAgentSessionRegistry();
        var session = Session(Guid.NewGuid());

        registry.Register(session);
        Assert.Equal(session, registry.Resolve(session.SessionId));
        Assert.Equal(session, registry.ResolveByToken(session.BusToken));

        registry.Unregister(session.SessionId);
        Assert.Null(registry.Resolve(session.SessionId));
        Assert.Null(registry.ResolveByToken(session.BusToken));
    }

    [Fact]
    public void Una_sessione_non_si_riassegna_a_un_altro_agente()
    {
        var registry = new InMemoryAgentSessionRegistry();
        var id = Guid.NewGuid();
        registry.Register(Session(id));

        Assert.Throws<InvalidOperationException>(() => registry.Register(Session(id, "ops.dev")));
        Assert.Equal("ops.calendario", registry.Resolve(id)!.Identity.AgentId);
    }

    [Fact]
    public void Due_sessioni_non_condividono_il_token()
    {
        var registry = new InMemoryAgentSessionRegistry();
        var first = Session(Guid.NewGuid());
        registry.Register(first);

        Assert.Throws<InvalidOperationException>(() => registry.Register(Session(Guid.NewGuid(), "ops.dev", first.BusToken)));
        Assert.Equal("ops.calendario", registry.ResolveByToken(first.BusToken)!.Identity.AgentId);
    }

    [Fact]
    public void Un_token_corto_o_vuoto_e_rifiutato()
    {
        var registry = new InMemoryAgentSessionRegistry();
        Assert.Throws<ArgumentException>(() => registry.Register(Session(Guid.NewGuid(), token: "corto")));
        Assert.Throws<ArgumentException>(() => registry.Register(Session(Guid.NewGuid(), token: "")));
    }

    [Fact]
    public void I_token_generati_sono_lunghi_e_diversi()
    {
        var a = InMemoryAgentSessionRegistry.NewBusToken();
        var b = InMemoryAgentSessionRegistry.NewBusToken();
        Assert.NotEqual(a, b);
        Assert.True(a.Length >= 43);
        Assert.DoesNotContain('=', a);
    }

    [Fact]
    public void Una_sessione_contaminata_resta_tale_fino_a_fine_turno_e_una_sconosciuta_non_fa_nulla()
    {
        var registry = new InMemoryAgentSessionRegistry();
        var session = Session(Guid.NewGuid());
        registry.Register(session);

        registry.MarkExternal(session.SessionId);
        registry.MarkExternal(session.SessionId);
        registry.MarkExternal(Guid.NewGuid());

        Assert.Equal(TrustLevel.ExternalSanitized, registry.Resolve(session.SessionId)!.Trust);
        Assert.Equal(TrustLevel.ExternalSanitized, registry.ResolveByToken(session.BusToken)!.Trust);
        registry.Unregister(session.SessionId);
        Assert.Null(registry.Resolve(session.SessionId));
    }

    [Fact]
    public void Una_sessione_vuota_e_rifiutata()
    {
        var registry = new InMemoryAgentSessionRegistry();
        Assert.Throws<ArgumentException>(() => registry.Register(Session(Guid.Empty)));
    }
}
