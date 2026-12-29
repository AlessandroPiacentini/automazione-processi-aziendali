using Xunit;

namespace GECO.Omni.Workforce.Orchestration.Tests;

public sealed class RunnerLaneTests
{
    [Fact]
    public void RunnerOptionsHaveAReservedLaneForTheHomeTenant()
    {
        var options = new RunnerOptions { PriorityTenant = "personale" };
        Assert.Equal("personale", options.PriorityTenant);
        Assert.True(options.PrioritySlots >= 1);
    }
}
