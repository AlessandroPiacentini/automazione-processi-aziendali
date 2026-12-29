namespace GECO.Omni.Audit;

/// <summary>
/// Evento di audit immutabile e concatenato (T-00.4.2): <see cref="Hash"/> è calcolato da tutti gli
/// altri campi più <see cref="PrevHash"/> (l'hash dell'evento precedente nella catena) — alterare
/// un qualsiasi campo di un evento passato invalida la catena a partire da quel punto, rilevabile
/// da <see cref="IAuditLog.VerifyIntegrityAsync"/>. Il calcolo è in <see cref="AuditHashChain"/>.
/// </summary>
/// <param name="Id">Identificatore univoco dell'evento.</param>
/// <param name="Timestamp">Momento della registrazione (UTC).</param>
/// <param name="Actor">Chi ha compiuto l'azione (es. nome profilo agent, utente, sistema).</param>
/// <param name="Action">Cosa è stato fatto (es. nome del tool, tipo di operazione).</param>
/// <param name="Target">Su cosa è stata compiuta l'azione (es. risorsa, file, id entità).</param>
/// <param name="InputHash">Hash dell'input dell'azione, se disponibile (mai il payload grezzo).</param>
/// <param name="Outcome">Esito dell'azione (es. "Allowed", "Blocked", "Error").</param>
/// <param name="StateBeforeHash">Hash dello stato prima dell'azione, se applicabile.</param>
/// <param name="StateAfterHash">Hash dello stato dopo l'azione, se applicabile.</param>
/// <param name="PrevHash">Hash dell'evento precedente nella catena (genesi: <see cref="AuditHashChain.GenesisHash"/>).</param>
/// <param name="Hash">Hash di questo evento (copre tutti i campi sopra, incluso <see cref="PrevHash"/>).</param>
public sealed record AuditEvent(
    string Id,
    DateTime Timestamp,
    string Actor,
    string Action,
    string Target,
    string? InputHash,
    string Outcome,
    string? StateBeforeHash,
    string? StateAfterHash,
    string PrevHash,
    string Hash);

/// <summary>
/// Input per <see cref="IAuditLog.AppendAsync"/> — il chiamante non conosce (né deve conoscere)
/// <see cref="AuditEvent.PrevHash"/>/<see cref="AuditEvent.Hash"/>: li calcola il log stesso in
/// base alla posizione nella catena.
/// </summary>
public sealed record AuditEventDraft(
    string Actor,
    string Action,
    string Target,
    string? InputHash = null,
    string Outcome = "Success",
    string? StateBeforeHash = null,
    string? StateAfterHash = null);
