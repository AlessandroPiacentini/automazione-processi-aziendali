using GECO.Omni.Abstractions;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>
/// Traduce un errore tecnico in un messaggio amichevole per la UI — mai uno stacktrace (spec H2).
/// Identico a <c>FriendlyErrors</c> (App.CqsDemoWeb): nessuna logica specifica al dominio CQS qui.
/// </summary>
internal static class FriendlyErrors
{
    private const string RateLimit = "Il servizio è temporaneamente sovraccarico (troppe richieste). Riprova tra qualche secondo.";
    private const string Generico = "Si è verificato un problema tecnico durante l'istruttoria. Riprova.";

    public static string DaMessaggio(string messaggioTecnico) =>
        messaggioTecnico.Contains("429") || messaggioTecnico.Contains("rate limit", StringComparison.OrdinalIgnoreCase)
            ? RateLimit
            : Generico;

    public static string DaEccezione(Exception ex) => ex switch
    {
        AiHttpException { Status: 429 } => RateLimit,
        _ => DaMessaggio(ex.Message),
    };
}
