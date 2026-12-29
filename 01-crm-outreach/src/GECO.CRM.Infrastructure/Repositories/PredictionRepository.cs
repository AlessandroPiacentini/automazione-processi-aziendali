using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.CRM.Infrastructure.Repositories;

public class PredictionRepository(CrmDbContext dbContext) : IPredictionRepository
{
    public Task<Prediction?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Predictions.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task AddAsync(Prediction prediction, CancellationToken cancellationToken = default) =>
        await dbContext.Predictions.AddAsync(prediction, cancellationToken);

    public async Task<IReadOnlyList<Prediction>> GetByDecisionIdAsync(Guid decisionId, CancellationToken cancellationToken = default)
    {
        return await dbContext.Predictions.AsNoTracking()
            .Where(p => p.DecisionId == decisionId)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Prediction>> GetDueUnresolvedAsync(DateTime asOf, CancellationToken cancellationToken = default)
    {
        return await dbContext.Predictions
            .Where(p => p.HorizonAt <= asOf && p.ActualOutcome == null)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Prediction>> GetResolvedAsync(PredictionType predictionType, DateTime from, DateTime to, CancellationToken cancellationToken = default)
    {
        return await dbContext.Predictions.AsNoTracking()
            .Where(p => p.PredictionType == predictionType && p.ActualOutcome != null && p.ResolvedAt >= from && p.ResolvedAt <= to)
            .ToListAsync(cancellationToken);
    }
}
