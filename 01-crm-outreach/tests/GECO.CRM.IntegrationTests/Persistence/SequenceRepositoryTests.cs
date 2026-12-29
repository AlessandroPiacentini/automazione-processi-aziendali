using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.IntegrationTests.Persistence;

public class SequenceRepositoryTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private ISequenceRepository _sequenceRepository = null!;
    private IContactRepository _contactRepository = null!;
    private IVerticalRepository _verticalRepository = null!;
    private IUnitOfWork _unitOfWork = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _sequenceRepository = new SequenceRepository(_dbContext);
        _contactRepository = new ContactRepository(_dbContext);
        _verticalRepository = new VerticalRepository(_dbContext);
        _unitOfWork = new UnitOfWork(_dbContext);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<Contact> SeedContactAsync()
    {
        var contact = Contact.Create("TestCo", "Mario Rossi", "Ruolo", "segmento", ContactSource.RicercaMail);
        await _contactRepository.AddAsync(contact);
        await _unitOfWork.SaveChangesAsync();
        return contact;
    }

    private async Task<Sequence> SeedSequenceAsync(string key = "cqs-standard")
    {
        var vertical = Vertical.Create("cqs", "CQS");
        await _verticalRepository.AddAsync(vertical);
        await _unitOfWork.SaveChangesAsync();

        var sequence = Sequence.Create(vertical.Id, key, "CQS standard");
        sequence.AddStep(1, 0, "cqs-vertici", SequenceChannel.Email, StepCondition.Sempre);
        sequence.AddStep(2, 4, "cqs-follow-up-4gg", SequenceChannel.Email, StepCondition.NoReply);
        sequence.AddStep(3, 11, "cqs-follow-up-11gg-chiusura", SequenceChannel.Email, StepCondition.NoReply);
        await _sequenceRepository.AddAsync(sequence);
        await _unitOfWork.SaveChangesAsync();
        return sequence;
    }

    [Fact]
    public async Task GetByKeyAsync_ReturnsSequenceWithSteps()
    {
        await SeedSequenceAsync();

        var reloaded = await _sequenceRepository.GetByKeyAsync("cqs-standard");

        Assert.NotNull(reloaded);
        Assert.Equal(3, reloaded!.Steps.Count);
    }

    [Fact]
    public async Task TwoActiveEnrollmentsForSameContact_ViolatesUniqueConstraint()
    {
        var sequence = await SeedSequenceAsync();
        var contact = await SeedContactAsync();

        var first = SequenceEnrollment.Create(contact.Id, sequence.Id, currentStep: 1, nextStepDueAt: DateTime.UtcNow);
        await _sequenceRepository.AddEnrollmentAsync(first);
        await _unitOfWork.SaveChangesAsync();

        var second = SequenceEnrollment.Create(contact.Id, sequence.Id, currentStep: 0, nextStepDueAt: DateTime.UtcNow);
        await _sequenceRepository.AddEnrollmentAsync(second);

        await Assert.ThrowsAsync<DbUpdateException>(() => _unitOfWork.SaveChangesAsync());
    }

    [Fact]
    public async Task TwoEnrollments_SecondAfterFirstStopped_DoesNotViolateConstraint()
    {
        var sequence = await SeedSequenceAsync();
        var contact = await SeedContactAsync();

        var first = SequenceEnrollment.Create(contact.Id, sequence.Id, currentStep: 1, nextStepDueAt: DateTime.UtcNow);
        await _sequenceRepository.AddEnrollmentAsync(first);
        await _unitOfWork.SaveChangesAsync();

        first.Stop("Risposto");
        await _unitOfWork.SaveChangesAsync();

        var second = SequenceEnrollment.Create(contact.Id, sequence.Id, currentStep: 0, nextStepDueAt: DateTime.UtcNow);
        await _sequenceRepository.AddEnrollmentAsync(second);

        await _unitOfWork.SaveChangesAsync(); // non deve sollevare: solo la prima era Attiva
        var active = await _sequenceRepository.GetActiveEnrollmentForContactAsync(contact.Id);
        Assert.Equal(second.Id, active!.Id);
    }

    [Fact]
    public async Task GetDueEnrollmentsAsync_OnlyReturnsActiveAndDue()
    {
        var sequence = await SeedSequenceAsync();
        var dueContact = await SeedContactAsync();
        var notDueContact = await SeedContactAsync();

        var due = SequenceEnrollment.Create(dueContact.Id, sequence.Id, currentStep: 1, nextStepDueAt: DateTime.UtcNow.AddMinutes(-5));
        var notDue = SequenceEnrollment.Create(notDueContact.Id, sequence.Id, currentStep: 1, nextStepDueAt: DateTime.UtcNow.AddDays(2));
        await _sequenceRepository.AddEnrollmentAsync(due);
        await _sequenceRepository.AddEnrollmentAsync(notDue);
        await _unitOfWork.SaveChangesAsync();

        var dueEnrollments = await _sequenceRepository.GetDueEnrollmentsAsync(DateTime.UtcNow, 50);

        var onlyDue = Assert.Single(dueEnrollments);
        Assert.Equal(due.Id, onlyDue.Id);
    }
}
