namespace GECO.Omni.Workforce;

/// <summary>
/// Chi è un agente per il sistema: id del manifest (es. <c>ops.calendario</c>, <c>cons.cliente-beta.developer-1</c>)
/// e tenant (<c>personale</c> o l'id di un cliente). La impostano il Bus e il Runner, <b>mai l'agente</b>: nessun
/// contratto di Workforce la legge da un argomento prodotto da un modello (anti-spoofing, doc 07 §1).
/// </summary>
/// <param name="AgentId">Id del manifest dell'agente.</param>
/// <param name="TenantId">Tenant dell'agente.</param>
public sealed record AgentIdentity(string AgentId, string TenantId);
