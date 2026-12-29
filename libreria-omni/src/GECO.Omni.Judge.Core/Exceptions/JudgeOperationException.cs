namespace GECO.Omni.Judge.Core;

/// <summary>
/// Eccezione sollevata dalla pipeline di giudizio per errori non recuperabili: fallimento di
/// uno step, pipeline conclusa senza produrre un verdetto, o API a caso persistente invocate
/// senza un backend di storage registrato.
/// </summary>
public class JudgeOperationException : Exception
{
    /// <summary>Inizializza una nuova istanza con un messaggio.</summary>
    public JudgeOperationException(string message) : base(message) { }

    /// <summary>Inizializza una nuova istanza con un messaggio e un'eccezione interna.</summary>
    public JudgeOperationException(string message, Exception inner) : base(message, inner) { }
}
