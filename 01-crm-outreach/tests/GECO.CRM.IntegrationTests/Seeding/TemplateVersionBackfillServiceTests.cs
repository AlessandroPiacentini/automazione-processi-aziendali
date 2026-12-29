using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Seeding;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace GECO.CRM.IntegrationTests.Seeding;

/// <summary>T16.1 punto 7 — ogni EmailTemplate esistente diventa la sua MessageTemplateVersion v1 in braccio "champion", backfill idempotente.</summary>
public class TemplateVersionBackfillServiceTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private TemplateVersionBackfillService _service = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _service = new TemplateVersionBackfillService(_dbContext, NullLogger<TemplateVersionBackfillService>.Instance);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<EmailTemplate> SeedTemplateAsync(string key = "ricerca-01")
    {
        var template = EmailTemplate.Create(key, "Oggetto", "<p>Corpo</p>", "decisori", TemplateVariant.Vertici);
        _dbContext.EmailTemplates.Add(template);
        await _dbContext.SaveChangesAsync();
        return template;
    }

    [Fact]
    public async Task RunAsync_ExistingTemplate_CreatesChampionV1AndSetsActiveVersionId()
    {
        var template = await SeedTemplateAsync();

        var result = await _service.RunAsync();

        Assert.Equal(1, result.VersionsCreated);
        var reloadedTemplate = await _dbContext.EmailTemplates.FirstAsync(t => t.Id == template.Id);
        Assert.NotNull(reloadedTemplate.ActiveVersionId);

        var version = await _dbContext.MessageTemplateVersions.FirstAsync(v => v.Id == reloadedTemplate.ActiveVersionId);
        Assert.Equal("ricerca-01", version.TemplateKey);
        Assert.Equal(1, version.Version);
        Assert.Equal("champion", version.ExperimentArm);
        Assert.Equal(TemplateArmStatus.Attivo, version.Status);
        Assert.Equal(template.Subject, version.Subject);
        Assert.Equal(template.HtmlBody, version.HtmlBody);
    }

    [Fact]
    public async Task RunAsync_RunTwice_LeavesDatabaseUnchanged()
    {
        await SeedTemplateAsync();
        await _service.RunAsync();
        var versionsAfterFirst = await _dbContext.MessageTemplateVersions.ToListAsync();

        var second = await _service.RunAsync();
        var versionsAfterSecond = await _dbContext.MessageTemplateVersions.ToListAsync();

        Assert.Equal(0, second.VersionsCreated);
        Assert.Single(versionsAfterFirst);
        Assert.Single(versionsAfterSecond);
        Assert.Equal(versionsAfterFirst[0].Id, versionsAfterSecond[0].Id);
    }

    [Fact]
    public async Task RunAsync_MultipleTemplates_CreatesOneVersionEach()
    {
        await SeedTemplateAsync("ricerca-01");
        await SeedTemplateAsync("cqs-vertici");

        var result = await _service.RunAsync();

        Assert.Equal(2, result.VersionsCreated);
        Assert.Equal(2, await _dbContext.MessageTemplateVersions.CountAsync());
    }
}
