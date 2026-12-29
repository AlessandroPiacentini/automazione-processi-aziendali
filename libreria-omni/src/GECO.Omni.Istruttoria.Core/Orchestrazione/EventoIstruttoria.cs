namespace GECO.Omni.Istruttoria.Core.Orchestrazione;

/// <summary>
/// F2.5 (22/09): l'avanzamento di <see cref="OrchestratoreIstruttoria"/> — equivalente tipizzato e
/// senza SSE degli eventi che <c>LiveTranslatorGenerico</c> (App.IstruttoriaDemoWeb) sintetizzava dallo
/// stream dell'agente. Un solo vocabolario chiuso di eventi, non uno per host.
/// </summary>
public abstract record EventoIstruttoria;

/// <summary>Un nodo della pipeline (<c>definizione.Pipeline</c>, per capacità) ha iniziato a eseguire.</summary>
public sealed record NodoAvviato(string Capacita) : EventoIstruttoria;

/// <summary>Un nodo ha raggiunto uno stato terminale. <paramref name="Stato"/>: <c>"pass"</c> o <c>"block"</c> — mai un terzo valore (un blocco non impedisce agli altri nodi di eseguire: F2.5 esegue sempre tutti i passi possibili, "cause tutte").</summary>
public sealed record NodoConcluso(string Capacita, string Stato, string? Dettaglio) : EventoIstruttoria;

/// <summary>
/// Un passo ha fallito per una causa tecnica (rete, timeout dopo i tentativi previsti, eccezione non
/// prevista) — <b>non</b> un esito di dominio (quello è sempre <see cref="NodoConcluso"/> con
/// <c>Stato: "block"</c>). Il nodo resta senza stato terminale: <c>DerivatoreEsito</c> lo riporta come
/// "Errore — controllo non concluso", mai un esito silenzioso.
/// </summary>
public sealed record ErroreTecnico(string Capacita, string Causa) : EventoIstruttoria;

/// <summary>Ultimo evento dello stream — lo stato finale e l'esito derivato, per il chiamante che non vuole rifare da sé <c>DerivatoreEsito.Deriva</c>.</summary>
public sealed record IstruttoriaConclusa(GECO.Omni.Istruttoria.Core.Esito.StatoIstruttoria Stato, GECO.Omni.Istruttoria.Core.Esito.EsitoIstruttoria Esito) : EventoIstruttoria;
