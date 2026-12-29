using System.Text.Json;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Registry;

namespace GECO.Omni.Workforce.Orchestration;

/// <summary>Il compito di onboarding che il Project Manager riceve quando un reparto parte (<c>/reparto avvia</c> oppure la creazione approvata dal CEO dopo il kickoff).</summary>
public static class DepartmentOnboarding
{
    /// <summary>Pubblica il task di onboarding al PM del reparto.</summary>
    public static async ValueTask PublishAsync(IAgentBus bus, AgentLifecycle lifecycle, string tenantId, DateTimeOffset now, CancellationToken ct, bool retry = false)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(lifecycle);
        var tenant = lifecycle.Tenants.Find(tenantId)!;
        var repo = tenant.Repositories[0];
        var team = string.Join(", ", tenant.Roles.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Key} = `{r.Value}`"));
        var text = $"Onboarding del reparto «{tenant.Nome}» (repository {repo.Id}, ramo base {repo.BaseBranch}). Coordina questi due compiti e poi scrivi il report al CEO (notify_user) con le domande aperte da girare al committente. "
            + "1) Al Knowledge Keeper: analizza il repository e scrivi in docs/context architettura.md, build-e-test.md, convenzioni.md, dominio.md, aree-fragili.md (i comandi di build e test sono configurati dal CEO: "
            + $"build «{repo.BuildCommand ?? "—"}», test «{repo.TestCommand ?? "—"}»). 2) Al Test Runner: registra la baseline del ramo base con run_verification (baseline: true) e riferisci quanti test sono verdi, rossi e saltati. "
            + $"Per delegare usa ESATTAMENTE questi id (delegate_task, a = id): {team}. " + "Non accettare altro lavoro: il reparto diventa operativo solo quando il CEO lo decide.";
        var id = retry ? $"onboarding_{tenantId}_{Ids.New("r")}" : $"onboarding_{tenantId}";
        var message = new BusMessage(id, Ids.New("trc"), Ids.New("spn"), null, id, tenantId, BusAddress.User, BusAddress.Agent(tenant.Roles["pm"]), MessageType.Task, NotificationPriority.Normal, TrustLevel.Internal,
            JsonSerializer.SerializeToElement(new { testo = text, origine = "onboarding", fase = "onboarding" }), null, null, null, now);
        await bus.PublishAsync(message, ct).ConfigureAwait(false);
    }
}
