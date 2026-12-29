using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using Xunit;

namespace GECO.Omni.Workforce.Domain.Tests;

public sealed class CapabilityCatalogTests
{
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static CapabilityCatalog Calendar() => new(
        [
            new CapabilityDefinition("calendar.read", CapabilityRisk.Low),
            new CapabilityDefinition("calendar.create_personal", CapabilityRisk.Medium),
            new CapabilityDefinition("calendar.create_with_guests", CapabilityRisk.High),
            new CapabilityDefinition("bus.notify", CapabilityRisk.Low, Baseline: true),
        ],
        [
            new ToolMapping("mcp__geco-calendar__create_event", "calendar.create_with_guests", [new ArgumentCondition("attendees", ConditionKind.NonEmpty)]),
            new ToolMapping("mcp__geco-calendar__create_event", "calendar.create_personal"),
            new ToolMapping("mcp__geco-calendar__list_*", "calendar.read"),
            new ToolMapping("mcp__geco-bus__notify_user", "bus.notify"),
        ]);

    [Fact]
    public void Un_tool_senza_regola_non_ha_capability()
    {
        Assert.Null(Calendar().Resolve("Bash", Json("{}")));
        Assert.Null(Calendar().Resolve("", Json("{}")));
        Assert.Null(Calendar().Resolve("mcp__geco-calendar__delete_event", Json("{}")));
    }

    [Fact]
    public void La_prima_regola_che_corrisponde_decide_e_le_condizioni_sugli_argomenti_contano()
    {
        var catalog = Calendar();
        Assert.Equal("calendar.create_with_guests", catalog.Resolve("mcp__geco-calendar__create_event", Json("""{"attendees":["a@x.it"]}"""))!.Name);
        Assert.Equal("calendar.create_personal", catalog.Resolve("mcp__geco-calendar__create_event", Json("""{"attendees":[]}"""))!.Name);
        Assert.Equal("calendar.create_personal", catalog.Resolve("mcp__geco-calendar__create_event", Json("""{"title":"x"}"""))!.Name);
        Assert.Equal("calendar.create_personal", catalog.Resolve("mcp__geco-calendar__create_event", default)!.Name);
    }

    [Fact]
    public void Un_prefisso_con_asterisco_copre_la_famiglia_ma_non_il_resto()
    {
        var catalog = Calendar();
        Assert.Equal("calendar.read", catalog.Resolve("mcp__geco-calendar__list_events", Json("{}"))!.Name);
        Assert.Null(catalog.Resolve("mcp__geco-calendar__lis", Json("{}")));
        Assert.Null(catalog.Resolve("mcp__altro__list_events", Json("{}")));
    }

    [Theory]
    [InlineData("""{"a":{"b":"x"}}""", "a.b", ConditionKind.Equals, "x", true)]
    [InlineData("""{"a":{"b":"y"}}""", "a.b", ConditionKind.Equals, "x", false)]
    [InlineData("""{"a":{"b":1}}""", "a.b", ConditionKind.Equals, "1", false)]
    [InlineData("""{"a":""}""", "a", ConditionKind.Empty, null, true)]
    [InlineData("""{"a":"  "}""", "a", ConditionKind.Empty, null, true)]
    [InlineData("""{}""", "a", ConditionKind.Empty, null, true)]
    [InlineData("""{"a":null}""", "a", ConditionKind.NonEmpty, null, false)]
    [InlineData("""{"a":false}""", "a", ConditionKind.NonEmpty, null, false)]
    [InlineData("""{"a":true}""", "a", ConditionKind.NonEmpty, null, true)]
    [InlineData("""{"a":{"x":1}}""", "a", ConditionKind.NonEmpty, null, true)]
    [InlineData("""[1]""", "a", ConditionKind.NonEmpty, null, false)]
    public void Le_condizioni_sugli_argomenti(string json, string path, ConditionKind kind, string? value, bool expected) =>
        Assert.Equal(expected, new ArgumentCondition(path, kind, value).Matches(Json(json)));

    [Fact]
    public void Una_regola_verso_una_capability_sconosciuta_o_troppo_larga_e_rifiutata()
    {
        CapabilityDefinition[] caps = [new("a.b", CapabilityRisk.Low)];
        Assert.Throws<ArgumentException>(() => new CapabilityCatalog(caps, [new ToolMapping("t", "x.y")]));
        Assert.Throws<ArgumentException>(() => new CapabilityCatalog(caps, [new ToolMapping("*", "a.b")]));
        Assert.Throws<ArgumentException>(() => new CapabilityCatalog(caps, [new ToolMapping("", "a.b")]));
    }

    [Fact]
    public void Una_capability_con_jolly_o_duplicata_e_rifiutata()
    {
        Assert.Throws<ArgumentException>(() => new CapabilityCatalog([new("a.*", CapabilityRisk.Low)], []));
        Assert.Throws<ArgumentException>(() => new CapabilityCatalog([new("a", CapabilityRisk.Low)], []));
        Assert.Throws<ArgumentException>(() => new CapabilityCatalog([new("a.b", CapabilityRisk.Low), new("a.b", CapabilityRisk.High)], []));
    }

    [Fact]
    public void L_hash_degli_argomenti_non_dipende_da_ordine_chiavi_e_spazi_ma_dal_contenuto()
    {
        var a = ToolCallHasher.Hash(Json("""{"x":1,"y":{"b":2,"a":[1,2]}}"""));
        var b = ToolCallHasher.Hash(Json("""  { "y" : { "a":[1,2], "b":2 }, "x":1 }  """));
        Assert.Equal(a, b);
        Assert.NotEqual(a, ToolCallHasher.Hash(Json("""{"x":1,"y":{"b":2,"a":[2,1]}}""")));
        Assert.NotEqual(a, ToolCallHasher.Hash(Json("""{"x":2,"y":{"b":2,"a":[1,2]}}""")));
        Assert.NotEqual(ToolCallHasher.Hash(Json("""{"x":"1"}""")), ToolCallHasher.Hash(Json("""{"x":1}""")));
        Assert.Equal(ToolCallHasher.HashNone(), ToolCallHasher.Hash(Json("null")));
    }
}
