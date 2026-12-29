namespace GECO.Omni.Cqs;

/// <summary>Violazione di una regola di dominio CQS non recuperabile (es. durata oltre i 120 mesi consentiti).</summary>
public sealed class CqsDomainException : Exception
{
    /// <summary>Crea l'eccezione con il messaggio che descrive la regola violata.</summary>
    public CqsDomainException(string message) : base(message)
    {
    }
}
