using GECO.Omni.Workforce.Domain;
using Xunit;

namespace GECO.Omni.Workforce.Domain.Tests;

public sealed class PermissionSetTests
{
    private static PermissionSet Set(string[]? allowed = null, string[]? approval = null, string[]? denied = null) => new(allowed, approval, denied);

    // ───────────── default deny ─────────────

    [Fact]
    public void Una_capability_non_elencata_e_negata()
    {
        var set = Set(allowed: ["calendar.read"]);
        Assert.Equal(PermissionOutcome.Denied, set.Evaluate("calendar.delete"));
        Assert.Equal(PermissionOutcome.Denied, set.Evaluate("crm.read"));
    }

    [Fact]
    public void Un_insieme_vuoto_nega_tutto()
    {
        Assert.Equal(PermissionOutcome.Denied, PermissionSet.None.Evaluate("calendar.read"));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("calendar.*")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("calendar")]
    [InlineData("Calendar.Read")]
    [InlineData("calendar..read")]
    public void Una_capability_jolly_o_malformata_e_negata_anche_se_tutto_e_consentito(string? capability)
    {
        var set = Set(allowed: ["*"]);
        Assert.Equal(PermissionOutcome.Denied, set.Evaluate(capability));
    }

    // ───────────── specificità ─────────────

    [Fact]
    public void Vietati_tutto_e_consentiti_espliciti_vuol_dire_solo_quelli()
    {
        // Il manifest di ops.calendario (doc 05 §1).
        var set = Set(
            allowed: ["calendar.read", "calendar.create_personal"],
            approval: ["calendar.move_with_guests", "calendar.delete", "calendar.create_with_guests"],
            denied: ["*"]);

        Assert.Equal(PermissionOutcome.Allowed, set.Evaluate("calendar.read"));
        Assert.Equal(PermissionOutcome.RequiresApproval, set.Evaluate("calendar.delete"));
        Assert.Equal(PermissionOutcome.Denied, set.Evaluate("calendar.share"));
        Assert.Equal(PermissionOutcome.Denied, set.Evaluate("payment.send"));
    }

    [Fact]
    public void Un_vietato_esatto_batte_un_prefisso_consentito()
    {
        var set = Set(allowed: ["calendar.*"], denied: ["calendar.delete"]);
        Assert.Equal(PermissionOutcome.Allowed, set.Evaluate("calendar.read"));
        Assert.Equal(PermissionOutcome.Denied, set.Evaluate("calendar.delete"));
    }

    [Fact]
    public void Un_approvazione_esatta_batte_un_prefisso_consentito()
    {
        var set = Set(allowed: ["calendar.*"], approval: ["calendar.delete"]);
        Assert.Equal(PermissionOutcome.RequiresApproval, set.Evaluate("calendar.delete"));
    }

    [Fact]
    public void Un_prefisso_piu_lungo_batte_uno_piu_corto()
    {
        var set = Set(allowed: ["repo.*"], denied: ["repo.push.*"]);
        Assert.Equal(PermissionOutcome.Allowed, set.Evaluate("repo.commit"));
        Assert.Equal(PermissionOutcome.Denied, set.Evaluate("repo.push.main"));
    }

    [Fact]
    public void A_parita_di_specificita_vince_la_voce_piu_stretta()
    {
        Assert.Equal(PermissionOutcome.Denied, Set(allowed: ["crm.read"], denied: ["crm.read"]).Evaluate("crm.read"));
        Assert.Equal(PermissionOutcome.RequiresApproval, Set(allowed: ["crm.read"], approval: ["crm.read"]).Evaluate("crm.read"));
        Assert.Equal(PermissionOutcome.Denied, Set(allowed: ["crm.*"], approval: ["crm.*"], denied: ["crm.*"]).Evaluate("crm.read"));
    }

    [Fact]
    public void Un_prefisso_non_copre_un_dominio_che_ne_e_solo_il_prefisso_testuale()
    {
        // "cal.*" non deve coprire "calendar.read".
        var set = Set(allowed: ["cal.*"]);
        Assert.Equal(PermissionOutcome.Denied, set.Evaluate("calendar.read"));
        Assert.Equal(PermissionOutcome.Allowed, set.Evaluate("cal.read"));
    }

    [Theory]
    [InlineData("calendar")]
    [InlineData("calendar.")]
    [InlineData("calendar.**")]
    [InlineData("Calendar.read")]
    [InlineData("calendar read")]
    [InlineData("")]
    public void Una_voce_malformata_nel_manifest_e_rifiutata(string voce)
    {
        Assert.Throws<ArgumentException>(() => Set(allowed: [voce]));
    }

    // ───────────── ORG-4 ─────────────

    [Fact]
    public void Un_figlio_uguale_al_padre_e_ammesso()
    {
        var padre = Set(allowed: ["calendar.read"], approval: ["calendar.delete"], denied: ["*"]);
        var figlio = Set(allowed: ["calendar.read"], approval: ["calendar.delete"], denied: ["*"]);
        Assert.True(figlio.IsWithin(padre, out var v), string.Join("; ", v));
    }

    [Fact]
    public void Un_figlio_piu_stretto_del_padre_e_ammesso()
    {
        var padre = Set(allowed: ["calendar.*", "crm.read"]);
        var figlio = Set(allowed: ["calendar.read"], approval: ["crm.read"], denied: ["*"]);
        Assert.True(figlio.IsWithin(padre, out var v), string.Join("; ", v));
    }

    [Fact]
    public void Un_figlio_con_una_capability_che_il_padre_non_ha_e_rifiutato()
    {
        var padre = Set(allowed: ["calendar.read"], denied: ["*"]);
        var figlio = Set(allowed: ["calendar.read", "crm.read"], denied: ["*"]);
        Assert.False(figlio.IsWithin(padre, out var v));
        Assert.Contains(v, x => x.StartsWith("crm.read", StringComparison.Ordinal));
    }

    [Fact]
    public void Un_figlio_che_consente_cio_che_il_padre_vuole_approvato_e_rifiutato()
    {
        var padre = Set(allowed: ["calendar.read"], approval: ["calendar.delete"]);
        var figlio = Set(allowed: ["calendar.read", "calendar.delete"]);
        Assert.False(figlio.IsWithin(padre, out _));
    }

    [Fact]
    public void Un_figlio_con_un_prefisso_largo_dove_il_padre_ha_capability_singole_e_rifiutato()
    {
        var padre = Set(allowed: ["calendar.read", "calendar.create_personal"]);
        var figlio = Set(allowed: ["calendar.*"]);
        Assert.False(figlio.IsWithin(padre, out var v));
        Assert.Contains(v, x => x.StartsWith("calendar.*", StringComparison.Ordinal));
    }

    [Fact]
    public void Un_figlio_con_tutto_consentito_e_rifiutato_sotto_un_padre_qualsiasi_che_non_lo_abbia()
    {
        var padre = Set(allowed: ["calendar.*", "crm.*"], approval: ["payment.*"]);
        var figlio = Set(allowed: ["*"]);
        Assert.False(figlio.IsWithin(padre, out _));
    }

    [Fact]
    public void Un_figlio_che_aggira_un_vietato_esatto_del_padre_con_un_prefisso_e_rifiutato()
    {
        var padre = Set(allowed: ["repo.*"], denied: ["repo.push_main"]);
        var figlio = Set(allowed: ["repo.*"]);
        Assert.False(figlio.IsWithin(padre, out var v));
        Assert.Contains(v, x => x.StartsWith("repo.push_main", StringComparison.Ordinal));
    }

    [Fact]
    public void Un_figlio_che_vieta_a_sua_volta_cio_che_il_padre_vieta_e_ammesso()
    {
        var padre = Set(allowed: ["repo.*"], denied: ["repo.push_main"]);
        var figlio = Set(allowed: ["repo.*"], denied: ["repo.push_main"]);
        Assert.True(figlio.IsWithin(padre, out var v), string.Join("; ", v));
    }

    [Fact]
    public void Un_figlio_con_approvazione_dove_il_padre_nega_e_rifiutato()
    {
        var padre = Set(allowed: ["crm.read"], denied: ["*"]);
        var figlio = Set(allowed: ["crm.read"], approval: ["crm.write"]);
        Assert.False(figlio.IsWithin(padre, out _));
    }
}
