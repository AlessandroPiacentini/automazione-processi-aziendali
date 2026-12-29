namespace GECO.Omni.Abstractions;

/// <summary>
/// Riceve i dati di utilizzo di ogni chiamata a un modello.
/// Registrare un'implementazione <b>Singleton</b> (il client del provider è un singleton e la risolve dalla radice) per tracciare i costi.
///
/// <para>
/// Il provider lo invoca <b>senza attenderlo</b> (<c>_ = sink.RecordAsync(...)</c>): il corpo parte in modo sincrono, nello stesso flusso
/// asincrono della chiamata. Quindi un'implementazione deve fare ciò che dipende dal flusso (leggere lo stato ambientale, aggiornare i
/// contatori interni, calcolare la riga) nella parte <b>sincrona</b>, prima di qualunque <c>await</c>, e non deve lanciare eccezioni.
/// </para>
/// </summary>
public interface IAiUsageSink
{
    /// <summary>
    /// Chiamato dopo ogni risposta completata. Le implementazioni non devono lanciare eccezioni;
    /// gli errori devono essere catturati e loggati internamente.
    /// </summary>
    Task RecordAsync(string model, AiUsage usage);

    /// <summary>
    /// Chiamato dal provider per ogni chiamata, riuscita o no (errore HTTP, rete, annullamento). L'implementazione di default
    /// lascia invariato il comportamento dei sink esistenti: inoltra a <see cref="RecordAsync(string, AiUsage)"/> i soli successi con uso
    /// e ignora il resto. Un sink che vuole vedere anche i fallimenti la sostituisce.
    /// </summary>
    Task RecordAsync(AiCallRecord call) =>
        call.Success && call.Usage is { } uso ? RecordAsync(call.Model, uso) : Task.CompletedTask;
}
