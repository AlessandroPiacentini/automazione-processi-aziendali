using System.Text.Json.Serialization;

namespace GECO.Omni.Workforce;

/// <summary>Lo stato di un lavoro di sviluppo.</summary>
public enum WorkItemState
{
    /// <summary>Aperto: in lavorazione o in verifica.</summary>
    Open,

    /// <summary>Unito sul ramo base con la Definition of Done soddisfatta e il ✅ del CEO.</summary>
    Merged,

    /// <summary>Annullato.</summary>
    Cancelled,
}

/// <summary>Un lavoro di sviluppo di un reparto (doc 12 §5).</summary>
/// <param name="Id">Id <c>wi-xxxxxxxx</c>.</param>
/// <param name="Tenant">Il reparto.</param>
/// <param name="Title">Titolo.</param>
/// <param name="Criteria">Criteri di accettazione.</param>
/// <param name="Priority">Priorità (<c>alta</c>, <c>media</c>, <c>bassa</c>).</param>
/// <param name="Author">L'agente sviluppatore.</param>
/// <param name="OpenedBy">Chi l'ha aperto (il Project Manager).</param>
/// <param name="Repository">Il repository.</param>
/// <param name="CreatedAt">Quando.</param>
/// <param name="State">Stato.</param>
/// <param name="Branch">Il ramo dello sviluppatore, noto alla prima verifica.</param>
/// <param name="MergeCommit">Il commit di merge, quando unito.</param>
public sealed record WorkItem(string Id, string Tenant, string Title, IReadOnlyList<string> Criteria, string Priority, string Author, string OpenedBy, string Repository,
    DateTimeOffset CreatedAt, WorkItemState State = WorkItemState.Open, string? Branch = null, string? MergeCommit = null);

/// <summary>Un test e il suo esito (<c>passed</c>, <c>failed</c>, <c>skipped</c>).</summary>
/// <param name="Name">Nome completo.</param>
/// <param name="Outcome">Esito.</param>
public sealed record TestResult(string Name, string Outcome);

/// <summary>Il risultato di una verifica eseguita dal control plane (mai dichiarato da un agente).</summary>
/// <param name="Id">Id.</param>
/// <param name="Tenant">Reparto.</param>
/// <param name="WorkItemId">Il work item, o null per la baseline.</param>
/// <param name="Repository">Repository.</param>
/// <param name="Ref">Il ramo verificato.</param>
/// <param name="Sha">Il commit verificato.</param>
/// <param name="AcceptanceRef">Il ramo dei test di accettazione unito per la verifica, se c'è.</param>
/// <param name="AcceptanceSha">Il commit dei test di accettazione.</param>
/// <param name="RequestedBy">Chi l'ha chiesta.</param>
/// <param name="At">Quando.</param>
/// <param name="BuildOk">Esito della build (null = non prevista).</param>
/// <param name="Tests">Esito dei test della suite completa.</param>
/// <param name="AcceptanceOk">Esito dei test di accettazione (null = non previsti).</param>
/// <param name="CoveragePercent">Copertura delle righe modificate (null = non misurabile).</param>
/// <param name="LogTail">Le ultime righe dell'output, per capire un fallimento.</param>
/// <param name="Baseline">Vero se è la baseline del ramo base.</param>
public sealed record VerificationRecord(string Id, string Tenant, string? WorkItemId, string Repository, string Ref, string Sha, string? AcceptanceRef, string? AcceptanceSha,
    string RequestedBy, DateTimeOffset At, bool? BuildOk, IReadOnlyList<TestResult> Tests, bool? AcceptanceOk, double? CoveragePercent, string LogTail, bool Baseline);

/// <summary>Un problema trovato da una review.</summary>
/// <param name="Severity"><c>bassa</c>, <c>media</c>, <c>alta</c>, <c>critica</c>.</param>
/// <param name="Text">Descrizione.</param>
public sealed record Finding(string Severity, string Text);

/// <summary>Il verdetto di un ruolo su un work item, legato al commit che ha visto.</summary>
/// <param name="WorkItemId">Il work item.</param>
/// <param name="Kind"><c>tech</c>, <c>security</c>, <c>acceptance</c>, <c>context</c>.</param>
/// <param name="Agent">Chi l'ha dato.</param>
/// <param name="Approved">Approvato o respinto.</param>
/// <param name="Notes">Note.</param>
/// <param name="Findings">I finding.</param>
/// <param name="Sha">Il commit valutato.</param>
/// <param name="NewDependencies">La modifica aggiunge dipendenze (solo tech).</param>
/// <param name="DependenciesApproved">Le nuove dipendenze sono approvate (solo tech).</param>
/// <param name="ChangesArchitecture">La modifica cambia architettura o dominio (solo tech).</param>
/// <param name="At">Quando.</param>
public sealed record Verdict(string WorkItemId, string Kind, string Agent, bool Approved, string Notes, IReadOnlyList<Finding> Findings, string Sha, bool NewDependencies,
    bool DependenciesApproved, bool ChangesArchitecture, DateTimeOffset At);

/// <summary>Lo stato dei work item, delle verifiche e dei verdetti (per tenant).</summary>
public interface IWorkItemStore
{
    /// <summary>Crea un work item.</summary>
    /// <param name="item">Il lavoro.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask CreateAsync(WorkItem item, CancellationToken ct = default);

    /// <summary>Un work item del tenant.</summary>
    /// <param name="tenant">Il reparto.</param>
    /// <param name="id">L'id.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask<WorkItem?> GetAsync(string tenant, string id, CancellationToken ct = default);

    /// <summary>I work item del tenant, dal più recente.</summary>
    /// <param name="tenant">Il reparto.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask<IReadOnlyList<WorkItem>> ListAsync(string tenant, CancellationToken ct = default);

    /// <summary>Sostituisce un work item (ramo, stato, merge).</summary>
    /// <param name="item">Il lavoro aggiornato.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask UpdateAsync(WorkItem item, CancellationToken ct = default);

    /// <summary>Registra una verifica (o la baseline).</summary>
    /// <param name="verification">La verifica.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask AddVerificationAsync(VerificationRecord verification, CancellationToken ct = default);

    /// <summary>L'ultima verifica di un work item.</summary>
    /// <param name="tenant">Il reparto.</param>
    /// <param name="workItemId">Il work item.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask<VerificationRecord?> LatestVerificationAsync(string tenant, string workItemId, CancellationToken ct = default);

    /// <summary>L'ultima baseline del repository.</summary>
    /// <param name="tenant">Il reparto.</param>
    /// <param name="repository">Il repository.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask<VerificationRecord?> BaselineAsync(string tenant, string repository, CancellationToken ct = default);

    /// <summary>Registra un verdetto.</summary>
    /// <param name="tenant">Il reparto.</param>
    /// <param name="verdict">Il verdetto.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask AddVerdictAsync(string tenant, Verdict verdict, CancellationToken ct = default);

    /// <summary>Tutti i verdetti di un work item, dal più vecchio.</summary>
    /// <param name="tenant">Il reparto.</param>
    /// <param name="workItemId">Il work item.</param>
    /// <param name="ct">Annullamento.</param>
    ValueTask<IReadOnlyList<Verdict>> VerdictsAsync(string tenant, string workItemId, CancellationToken ct = default);
}
