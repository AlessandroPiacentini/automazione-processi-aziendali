using GECO.CRM.Domain.Entities;

namespace GECO.CRM.UnitTests.Domain;

public class GuardrailStateTests
{
    [Fact]
    public void CreateEnabled_StartsEnabled()
    {
        var state = GuardrailState.CreateEnabled("global");

        Assert.True(state.SendingEnabled);
        Assert.Null(state.DisabledReason);
        Assert.Null(state.DisabledBy);
        Assert.Null(state.DisabledAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateEnabled_EmptyScope_Throws(string scope)
    {
        Assert.Throws<ArgumentException>(() => GuardrailState.CreateEnabled(scope));
    }

    [Fact]
    public void Disable_SetsReasonByAndTimestamp()
    {
        var state = GuardrailState.CreateEnabled("vertical:cqs");

        state.Disable("bounce anomalo", "Alessandro");

        Assert.False(state.SendingEnabled);
        Assert.Equal("bounce anomalo", state.DisabledReason);
        Assert.Equal("Alessandro", state.DisabledBy);
        Assert.NotNull(state.DisabledAt);
    }

    [Theory]
    [InlineData("", "Alessandro")]
    [InlineData("motivo", "")]
    public void Disable_EmptyReasonOrBy_Throws(string reason, string by)
    {
        var state = GuardrailState.CreateEnabled("global");

        Assert.Throws<ArgumentException>(() => state.Disable(reason, by));
    }

    [Fact]
    public void Enable_ClearsDisabledFields()
    {
        var state = GuardrailState.CreateEnabled("global");
        state.Disable("motivo", "Alessandro");

        state.Enable();

        Assert.True(state.SendingEnabled);
        Assert.Null(state.DisabledReason);
        Assert.Null(state.DisabledBy);
        Assert.Null(state.DisabledAt);
    }
}
