using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class AgentRunRepository(CrmDbContext dbContext) : IAgentRunRepository
{
    public Task<AgentRun?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.AgentRuns.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task AddAsync(AgentRun run, CancellationToken cancellationToken = default) =>
        await dbContext.AgentRuns.AddAsync(run, cancellationToken);

    public Task<AgentRun?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken cancellationToken = default) =>
        dbContext.AgentRuns.FirstOrDefaultAsync(r => r.IdempotencyKey == idempotencyKey, cancellationToken);

    public async Task<IReadOnlyList<AgentRun>> GetStuckRunsAsync(TimeSpan threshold, CancellationToken cancellationToken = default)
    {
        var cutoff = DateTime.UtcNow - threshold;
        return await dbContext.AgentRuns
            .Where(r => r.Status == RunStatus.InCorso && r.StartedAt <= cutoff)
            .ToListAsync(cancellationToken);
    }

    public async Task<AgentRunCostSummary> GetCostSummaryAsync(CancellationToken cancellationToken = default)
    {
        var totalCost = await dbContext.AgentRuns.SumAsync(r => (double?)r.EstimatedCostUnits, cancellationToken) ?? 0;

        var byVertical = await dbContext.AgentRuns
            .Where(r => r.VerticalId != null)
            .GroupBy(r => r.VerticalId!.Value)
            .Select(g => new { VerticalId = g.Key, Cost = g.Sum(r => r.EstimatedCostUnits) })
            .ToDictionaryAsync(x => x.VerticalId, x => x.Cost, cancellationToken);

        return new AgentRunCostSummary(totalCost, byVertical);
    }

    public async Task<AgentRunSearchResult> SearchAsync(AgentRunSearchQuery query, CancellationToken cancellationToken = default)
    {
        var filtered = dbContext.AgentRuns.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.RunType))
        {
            filtered = filtered.Where(r => r.RunType == query.RunType);
        }
        if (query.VerticalId is not null)
        {
            filtered = filtered.Where(r => r.VerticalId == query.VerticalId);
        }
        if (query.Status is not null)
        {
            filtered = filtered.Where(r => r.Status == query.Status);
        }
        if (query.Role is not null)
        {
            filtered = filtered.Where(r => r.Role == query.Role);
        }
        if (query.From is not null)
        {
            filtered = filtered.Where(r => r.StartedAt >= query.From);
        }
        if (query.To is not null)
        {
            filtered = filtered.Where(r => r.StartedAt <= query.To);
        }

        var totalCount = await filtered.CountAsync(cancellationToken);

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);

        var items = await filtered
            .OrderByDescending(r => r.StartedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new AgentRunSearchResult(items, totalCount, page, pageSize);
    }
}
