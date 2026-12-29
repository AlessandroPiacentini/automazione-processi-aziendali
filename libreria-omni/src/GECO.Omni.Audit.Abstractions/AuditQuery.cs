namespace GECO.Omni.Audit;

/// <summary>
/// Filtro per <see cref="IAuditLog.QueryAsync"/>: consultazione filtrata e paginata della catena.
/// <b>Non</b> è una verifica d'integrità — un sottoinsieme non è una catena verificabile a sé.
/// </summary>
/// <param name="Target">Se valorizzato, solo gli eventi con questo <see cref="AuditEvent.Target"/>.</param>
/// <param name="Action">Se valorizzato, solo gli eventi con questa <see cref="AuditEvent.Action"/>.</param>
/// <param name="Skip">Quanti eventi saltare, in ordine di inserimento (paginazione).</param>
/// <param name="Take">Quanti eventi restituire al più (0 = nessun limite).</param>
public sealed record AuditQuery(string? Target = null, string? Action = null, int Skip = 0, int Take = 0);
