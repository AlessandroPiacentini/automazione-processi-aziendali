namespace GECO.Omni.Workforce;

/// <summary>
/// L'organigramma vivo (Org Registry, doc 03 §2): chi esiste, a chi riporta, con quali permessi. Il PolicyEngine e il Bus
/// decidono da qui; nessuno dei due si fida di ciò che un agente dichiara su di sé.
/// </summary>
public interface IAgentRegistry
{
    /// <summary>L'agente del tenant con quell'id, o null.</summary>
    AgentRecord? Find(string tenant, string agentId);

    /// <summary>Tutti gli agenti del tenant.</summary>
    IReadOnlyList<AgentRecord> List(string tenant);
}

/// <summary>Stato nel ciclo di vita di un agente (doc 05 §3).</summary>
public enum AgentState
{
    /// <summary>Proposto, non attivato: non può lavorare (il valore di default).</summary>
    Draft = 0,
    /// <summary>In periodo di prova.</summary>
    Probation,
    /// <summary>Attivo.</summary>
    Active,
    /// <summary>Sospeso dal CEO, dal budget o da un incidente.</summary>
    Suspended,
    /// <summary>Licenziato: archiviato.</summary>
    Retired,
}

/// <summary>Ciò che il sistema sa di un agente, derivato dal manifest.</summary>
/// <param name="Identity">Id e tenant.</param>
/// <param name="Level">Livello (<c>operativo</c>, <c>manager</c>, <c>direttore</c>, <c>staff</c>, …).</param>
/// <param name="ReportsTo">Id del responsabile, o null se riporta al CEO.</param>
/// <param name="State">Stato.</param>
/// <param name="Allowed">Capability consentite.</param>
/// <param name="RequiresApproval">Capability con approvazione.</param>
/// <param name="Denied">Capability vietate.</param>
/// <param name="DailyTokenBudget">Tetto di token al giorno, o null se non fissato.</param>
/// <param name="LateralRelations">Agenti con cui può comunicare lateralmente (ORG-2).</param>
/// <param name="ExternalInputs">Vero se lavora su input esterni: la quarantena è obbligatoria.</param>
/// <param name="TaskTimeout">Durata massima di un turno.</param>
/// <param name="MaxTurns">Turni massimi per task.</param>
public sealed record AgentRecord(
    AgentIdentity Identity,
    string Level,
    string? ReportsTo,
    AgentState State,
    IReadOnlyList<string> Allowed,
    IReadOnlyList<string> RequiresApproval,
    IReadOnlyList<string> Denied,
    long? DailyTokenBudget,
    IReadOnlyList<string> LateralRelations,
    bool ExternalInputs,
    TimeSpan TaskTimeout,
    int MaxTurns);
