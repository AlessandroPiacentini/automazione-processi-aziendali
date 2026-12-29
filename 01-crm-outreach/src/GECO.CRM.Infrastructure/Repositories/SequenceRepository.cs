using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class SequenceRepository(CrmDbContext dbContext) : ISequenceRepository
{
    public Task<Sequence?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Sequences.Include(s => s.Steps).FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public Task<Sequence?> GetByKeyAsync(string key, CancellationToken cancellationToken = default) =>
        dbContext.Sequences.Include(s => s.Steps).FirstOrDefaultAsync(s => s.Key == key.Trim().ToLowerInvariant(), cancellationToken);

    public Task<Sequence?> GetActiveSequenceForVerticalAsync(Guid verticalId, CancellationToken cancellationToken = default) =>
        dbContext.Sequences.Include(s => s.Steps).FirstOrDefaultAsync(s => s.VerticalId == verticalId && s.IsActive, cancellationToken);

    public async Task<IReadOnlyList<Sequence>> ListAsync(Guid? verticalId = null, CancellationToken cancellationToken = default)
    {
        var query = dbContext.Sequences.Include(s => s.Steps).AsNoTracking().AsQueryable();
        if (verticalId is not null)
        {
            query = query.Where(s => s.VerticalId == verticalId);
        }
        return await query.OrderBy(s => s.Key).ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Sequence sequence, CancellationToken cancellationToken = default) =>
        await dbContext.Sequences.AddAsync(sequence, cancellationToken);

    public Task<SequenceEnrollment?> GetEnrollmentByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.SequenceEnrollments.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

    public Task<SequenceEnrollment?> GetActiveEnrollmentForContactAsync(Guid contactId, CancellationToken cancellationToken = default) =>
        dbContext.SequenceEnrollments.FirstOrDefaultAsync(e => e.ContactId == contactId && e.Status == EnrollmentStatus.Attiva, cancellationToken);

    public async Task<IReadOnlyList<SequenceEnrollment>> GetDueEnrollmentsAsync(DateTime now, int max, CancellationToken cancellationToken = default) =>
        await dbContext.SequenceEnrollments
            .Where(e => e.Status == EnrollmentStatus.Attiva && e.NextStepDueAt != null && e.NextStepDueAt <= now)
            .OrderBy(e => e.NextStepDueAt)
            .Take(max)
            .ToListAsync(cancellationToken);

    public async Task AddEnrollmentAsync(SequenceEnrollment enrollment, CancellationToken cancellationToken = default) =>
        await dbContext.SequenceEnrollments.AddAsync(enrollment, cancellationToken);

    public async Task<SequenceEnrollmentSearchResult> SearchEnrollmentsAsync(SequenceEnrollmentSearchQuery query, CancellationToken cancellationToken = default)
    {
        var filtered = dbContext.SequenceEnrollments.AsNoTracking().AsQueryable();

        if (query.VerticalId is not null)
        {
            var sequenceIds = await dbContext.Sequences.AsNoTracking()
                .Where(s => s.VerticalId == query.VerticalId)
                .Select(s => s.Id)
                .ToListAsync(cancellationToken);
            filtered = filtered.Where(e => sequenceIds.Contains(e.SequenceId));
        }
        if (query.Status is not null)
        {
            filtered = filtered.Where(e => e.Status == query.Status);
        }

        var totalCount = await filtered.CountAsync(cancellationToken);

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);
        var items = await filtered
            .OrderByDescending(e => e.EnrolledAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new SequenceEnrollmentSearchResult(items, totalCount, page, pageSize);
    }

    public async Task<IReadOnlyList<SequenceEnrollment>> GetEnrollmentsBySequenceAsync(Guid sequenceId, CancellationToken cancellationToken = default) =>
        await dbContext.SequenceEnrollments.AsNoTracking().Where(e => e.SequenceId == sequenceId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SendJob>> GetSentJobsForSequenceAsync(Guid sequenceId, CancellationToken cancellationToken = default)
    {
        var enrollmentIds = await dbContext.SequenceEnrollments.AsNoTracking()
            .Where(e => e.SequenceId == sequenceId)
            .Select(e => e.Id)
            .ToListAsync(cancellationToken);

        return await dbContext.SendJobs.AsNoTracking()
            .Where(j => j.EnrollmentId != null && enrollmentIds.Contains(j.EnrollmentId.Value) && j.Status == SendStatus.Inviata)
            .ToListAsync(cancellationToken);
    }
}
