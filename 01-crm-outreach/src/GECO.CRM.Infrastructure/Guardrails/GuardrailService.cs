using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace GECO.CRM.Infrastructure.Guardrails;

public class GuardrailService(CrmDbContext dbContext, IVerticalRepository verticalRepository, IConfiguration configuration) : IGuardrailService
{
    public const string GlobalScope = "global";

    public static string VerticalScope(string verticalKey) => $"vertical:{verticalKey.Trim().ToLowerInvariant()}";

    public async Task<bool> IsSendingEnabledAsync(Guid? verticalId, CancellationToken cancellationToken = default)
    {
        // Via 1 (env) valutata per prima e senza toccare il DB: deve funzionare anche se DB/UI sono
        // irraggiungibili.
        if (string.Equals(configuration["CRM_SENDING_DISABLED"], "true", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var globalState = await GetStateAsync(GlobalScope, cancellationToken);
        if (globalState is { SendingEnabled: false })
        {
            return false;
        }

        if (verticalId is null)
        {
            return true;
        }

        var vertical = await verticalRepository.GetByIdAsync(verticalId.Value, cancellationToken);
        if (vertical is null)
        {
            return true;
        }

        var verticalState = await GetStateAsync(VerticalScope(vertical.Key), cancellationToken);
        return verticalState is not { SendingEnabled: false };
    }

    public async Task DisableAsync(string scope, string reason, string by, CancellationToken cancellationToken = default)
    {
        var state = await dbContext.GuardrailStates.FirstOrDefaultAsync(s => s.Scope == scope, cancellationToken);
        if (state is null)
        {
            state = GuardrailState.CreateEnabled(scope);
            await dbContext.GuardrailStates.AddAsync(state, cancellationToken);
        }

        state.Disable(reason, by);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task EnableAsync(string scope, string by, CancellationToken cancellationToken = default)
    {
        var state = await dbContext.GuardrailStates.FirstOrDefaultAsync(s => s.Scope == scope, cancellationToken);
        if (state is null)
        {
            state = GuardrailState.CreateEnabled(scope);
            await dbContext.GuardrailStates.AddAsync(state, cancellationToken);
        }
        else
        {
            state.Enable();
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<GuardrailState>> GetAllStatesAsync(CancellationToken cancellationToken = default) =>
        await dbContext.GuardrailStates.AsNoTracking().OrderBy(s => s.Scope).ToListAsync(cancellationToken);

    private Task<GuardrailState?> GetStateAsync(string scope, CancellationToken cancellationToken) =>
        dbContext.GuardrailStates.AsNoTracking().FirstOrDefaultAsync(s => s.Scope == scope, cancellationToken);
}
