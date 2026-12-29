namespace GECO.Omni.Cqs.Core;

/// <summary>Descrizione di un campo atteso in un documento: nome logico, tipo indicativo, obbligatorietà.</summary>
/// <param name="Nome">Nome logico del campo, condiviso tra i tipi di documento quando rappresenta la stessa grandezza (es. <c>"CodiceFiscale"</c>), per abilitare il riscontro incrociato (FASE 3.3).</param>
/// <param name="Tipo">Tipo indicativo del valore atteso: <c>"string"</c>, <c>"decimal"</c> o <c>"date"</c>.</param>
/// <param name="Obbligatorio">True se il campo è atteso in ogni documento di questo tipo.</param>
/// <param name="Descrizione">
/// Chiarimento opzionale incluso nel prompt (R6-bis, <c>docs/plans/cqs-task-R6bis-correzioni.md</c>
/// Fix 1) per le "coppie gemelle" — due valori della stessa famiglia dove il modello può prendere
/// quello sbagliato (es. netto a pagare vs imponibile, TFR complessivo vs TFR del periodo). <c>null</c>
/// per la maggioranza dei campi, dove il nome da solo non è ambiguo.
/// </param>
public sealed record CampoSchema(string Nome, string Tipo, bool Obbligatorio, string? Descrizione = null);
