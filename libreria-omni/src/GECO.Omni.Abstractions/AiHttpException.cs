namespace GECO.Omni.Abstractions;

/// <summary>
/// Eccezione lanciata dall'implementazione <see cref="IAiResponsesClient"/> quando il provider
/// restituisce un errore HTTP. Consente agli strati superiori (GECO.Omni.Core) di intercettare
/// codici specifici (es. 400 session expired) senza dipendere dalle librerie del provider.
/// </summary>
public sealed class AiHttpException : Exception
{
    public int Status { get; }

    public AiHttpException(int status, string message, Exception? inner = null)
        : base(message, inner)
    {
        Status = status;
    }
}
