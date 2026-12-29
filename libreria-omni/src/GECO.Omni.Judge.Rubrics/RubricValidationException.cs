namespace GECO.Omni.Judge.Rubrics;

/// <summary>
/// Sollevata quando una rubrica caricata da file non supera la validazione strutturale
/// (JSON malformato, id criterio duplicato, peso non positivo, scala non valida, gating su un
/// nodo non-foglia). Aggrega tutti gli errori trovati, ciascuno con il percorso del criterio
/// nell'albero.
/// </summary>
public sealed class RubricValidationException : Exception
{
    /// <summary>Errori individuali, uno per violazione trovata.</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>Crea l'eccezione con l'elenco completo degli errori di validazione trovati.</summary>
    public RubricValidationException(IReadOnlyList<string> errors)
        : base(BuildMessage(errors))
    {
        Errors = errors;
    }

    private static string BuildMessage(IReadOnlyList<string> errors) =>
        $"Rubrica non valida ({errors.Count} errore/i):\n{string.Join("\n", errors)}";
}
