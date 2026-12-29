using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Repositories;

public interface IPredictionRepository
{
    Task<Prediction?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task AddAsync(Prediction prediction, CancellationToken cancellationToken = default);

    /// <summary>Le predizioni collegate a una decisione (dettaglio run: "predizione ed esito reale se risolta").</summary>
    Task<IReadOnlyList<Prediction>> GetByDecisionIdAsync(Guid decisionId, CancellationToken cancellationToken = default);

    /// <summary>Predizioni con orizzonte scaduto e non ancora risolte — usato dal resolver.</summary>
    Task<IReadOnlyList<Prediction>> GetDueUnresolvedAsync(DateTime asOf, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Prediction>> GetResolvedAsync(PredictionType predictionType, DateTime from, DateTime to, CancellationToken cancellationToken = default);
}
