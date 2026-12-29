using GECO.CRM.Domain.Entities;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace GECO.CRM.IntegrationTests.Guardrails;

public class GuardrailServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private VerticalRepository _verticalRepository = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();
        _verticalRepository = new VerticalRepository(_dbContext);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private GuardrailService BuildService(Dictionary<string, string?>? configValues = null) =>
        new(_dbContext, _verticalRepository, new ConfigurationBuilder().AddInMemoryCollection(configValues ?? []).Build());

    [Fact]
    public async Task IsSendingEnabledAsync_NoStateEverCreated_ReturnsTrue()
    {
        var service = BuildService();

        Assert.True(await service.IsSendingEnabledAsync(null));
    }

    [Fact]
    public async Task DisableAsync_GlobalScope_DisablesEverything()
    {
        var service = BuildService();

        await service.DisableAsync(GuardrailService.GlobalScope, "anomalia bounce", "Alessandro");

        Assert.False(await service.IsSendingEnabledAsync(null));
    }

    [Fact]
    public async Task DisableAsync_VerticalScope_StopsOnlyThatVertical()
    {
        var service = BuildService();
        var dogane = Vertical.Create("dogane", "Dogane");
        var cqs = Vertical.Create("cqs", "CQS");
        await _verticalRepository.AddAsync(dogane);
        await _verticalRepository.AddAsync(cqs);
        await _dbContext.SaveChangesAsync();

        await service.DisableAsync(GuardrailService.VerticalScope("dogane"), "test verticale fermo", "Alessandro");

        Assert.False(await service.IsSendingEnabledAsync(dogane.Id));
        Assert.True(await service.IsSendingEnabledAsync(cqs.Id));
        Assert.True(await service.IsSendingEnabledAsync(null)); // globale intatto
    }

    [Fact]
    public async Task EnableAsync_ReEnablesAfterDisable()
    {
        var service = BuildService();
        await service.DisableAsync(GuardrailService.GlobalScope, "motivo", "Alessandro");

        await service.EnableAsync(GuardrailService.GlobalScope, "Alessandro");

        Assert.True(await service.IsSendingEnabledAsync(null));
    }

    [Fact]
    public async Task IsSendingEnabledAsync_EnvVarTrue_OverridesEnabledDbState()
    {
        var service = BuildService(new Dictionary<string, string?> { ["CRM_SENDING_DISABLED"] = "true" });
        // Nessuno stato nel DB — di default sarebbe abilitato: la env var deve prevalere comunque.

        Assert.False(await service.IsSendingEnabledAsync(null));
    }

    [Fact]
    public async Task GetAllStatesAsync_ReturnsOnlyTouchedScopes()
    {
        var service = BuildService();
        await service.DisableAsync(GuardrailService.GlobalScope, "motivo", "Alessandro");

        var states = await service.GetAllStatesAsync();

        var state = Assert.Single(states);
        Assert.Equal(GuardrailService.GlobalScope, state.Scope);
    }
}
