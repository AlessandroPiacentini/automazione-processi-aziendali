using GECO.Omni.Cqs;

namespace GECO.Omni.Cqs.Core.Validazione;

/// <summary>
/// Passata di validazione condivisa tra <see cref="SchemaGuidedDocumentExtractor"/> e
/// <see cref="VisionDocumentExtractor"/> (R3 §4.3 + R4): entrambi restituiscono campi
/// grezzi con la confidence auto-dichiarata dall'LLM/modello vision, e questa classe applica le
/// stesse regole — <see cref="FieldFormatValidator"/> + gating "Da verificare" — a prescindere dal
/// canale (testo o immagine). Un solo posto dove la logica di composizione può disallinearsi tra i
/// due estrattori, non due copie.
/// </summary>
internal static class ConfidenzaComposita
{
    /// <summary>Applica la validazione di formato + il gating di soglia a tutti i campi grezzi di un documento.</summary>
    public static IReadOnlyList<CampoEstratto> Applica(TipoDocumento tipo, IReadOnlyList<CampoEstratto> grezzi, ExtractionOptions options)
    {
        var schemi = DocumentExtractionSchemas.PerTipo(tipo).ToDictionary(s => s.Nome);
        return grezzi.Select(campo => Componi(campo, schemi.GetValueOrDefault(campo.Nome), grezzi, options)).ToList();
    }

    private static CampoEstratto Componi(CampoEstratto campo, CampoSchema? schema, IReadOnlyList<CampoEstratto> tuttiICampi, ExtractionOptions options)
    {
        if (string.IsNullOrWhiteSpace(campo.Valore) || schema is null)
            return campo with { Nota = MarcaSeSottoSoglia(campo.Confidence, campo.Nota, options) };

        var validazione = FieldFormatValidator.Valida(schema, campo.Valore, tuttiICampi);
        if (validazione is not { Valido: false } esito)
            return campo with { Nota = MarcaSeSottoSoglia(campo.Confidence, campo.Nota, options) };

        var confidenzaComposita = Math.Min(campo.Confidence, options.ConfidenzaMassimaFormatoNonValido);
        var notaFormato = $"Formato non valido: {esito.Motivo}.";
        var notaCombinata = string.IsNullOrWhiteSpace(campo.Nota) ? notaFormato : $"{campo.Nota} {notaFormato}";

        return campo with
        {
            Confidence = confidenzaComposita,
            Nota = MarcaSeSottoSoglia(confidenzaComposita, notaCombinata, options),
        };
    }

    private static string? MarcaSeSottoSoglia(double confidence, string? notaOriginale, ExtractionOptions options)
    {
        if (confidence >= options.MinFieldConfidence)
            return notaOriginale;

        const string marcatore = "Da verificare: confidence sotto soglia.";
        return string.IsNullOrWhiteSpace(notaOriginale) ? marcatore : $"{marcatore} {notaOriginale}";
    }
}
