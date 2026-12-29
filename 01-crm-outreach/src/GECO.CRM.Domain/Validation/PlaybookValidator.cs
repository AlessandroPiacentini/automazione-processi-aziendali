using System.Text.Json;

namespace GECO.CRM.Domain.Validation;

/// <summary>
/// Logica pura sul <c>ContentJson</c> di un <see cref="Entities.Playbook"/>: nessun accesso a dati,
/// per questo vive nel dominio e non in Infrastructure — <see cref="Entities.Vertical.Activate"/> la
/// invoca direttamente.
/// </summary>
public static class PlaybookValidator
{
    private const int MinFonti = 2;
    private const int MinAngoliConProva = 2;

    /// <summary>
    /// Ciò che manca prima che un verticale possa passare ad Attivo. Lista vuota = pronto.
    /// Non lancia mai per contenuto assente/malformato: lo restituisce come voce mancante, così il
    /// chiamante può sempre mostrare all'utente un elenco puntuale invece di un'eccezione grezza.
    /// </summary>
    public static IReadOnlyList<string> ValidateForActivation(string? contentJson)
    {
        if (string.IsNullOrWhiteSpace(contentJson))
        {
            return ["il playbook non ha contenuto"];
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(contentJson);
        }
        catch (JsonException)
        {
            return ["il contenuto del playbook non è JSON valido"];
        }

        using (document)
        {
            var root = document.RootElement;
            var missing = new List<string>();

            var fontiCount = CountArray(root, "fonti");
            if (fontiCount < MinFonti)
            {
                missing.Add($"servono almeno {MinFonti} fonti dichiarate (trovate {fontiCount})");
            }

            var angoliConProva = CountAngoliConProva(root);
            if (angoliConProva < MinAngoliConProva)
            {
                missing.Add($"servono almeno {MinAngoliConProva} angoli con una prova non vuota (trovati {angoliConProva})");
            }

            if (!HasDeclaredCaps(root))
            {
                missing.Add("i cap non sono dichiarati (sezione 'soglie', campo 'cap_giornaliero' numerico)");
            }

            if (!root.TryGetProperty("vincoli_normativi", out _))
            {
                missing.Add("la sezione 'vincoli_normativi' non è dichiarata (deve essere presente, anche come lista vuota)");
            }

            return missing;
        }
    }

    private static int CountArray(JsonElement root, string propertyName)
    {
        return root.TryGetProperty(propertyName, out var element) && element.ValueKind == JsonValueKind.Array
            ? element.GetArrayLength()
            : 0;
    }

    private static int CountAngoliConProva(JsonElement root)
    {
        if (!root.TryGetProperty("angoli", out var angoli) || angoli.ValueKind != JsonValueKind.Array)
        {
            return 0;
        }

        var count = 0;
        foreach (var angolo in angoli.EnumerateArray())
        {
            if (angolo.ValueKind == JsonValueKind.Object
                && angolo.TryGetProperty("prova", out var prova)
                && prova.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(prova.GetString()))
            {
                count++;
            }
        }
        return count;
    }

    private static bool HasDeclaredCaps(JsonElement root)
    {
        return root.TryGetProperty("soglie", out var soglie)
            && soglie.ValueKind == JsonValueKind.Object
            && soglie.TryGetProperty("cap_giornaliero", out var cap)
            && cap.ValueKind == JsonValueKind.Number;
    }

    /// <summary>Letto a runtime da GuardrailEvaluator (G7): <c>soglie.consenti_email_probabili = true</c>. Assenza/JSON malformato = false, mai un'eccezione — un playbook silenziosamente permissivo sarebbe peggio di uno silenziosamente prudente.</summary>
    public static bool AllowsProbableEmails(string? contentJson)
    {
        if (string.IsNullOrWhiteSpace(contentJson))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(contentJson);
            return document.RootElement.TryGetProperty("soglie", out var soglie)
                && soglie.ValueKind == JsonValueKind.Object
                && soglie.TryGetProperty("consenti_email_probabili", out var flag)
                && flag.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// <c>soglie.dossier_completo_solo_dopo_risposta</c>: "è un guard-rail contro me
    /// stesso: la tentazione di ricercare troppo presto è reale e costa". Default <c>true</c> quando
    /// assente/malformato — la scelta prudente, coerente con <see cref="AllowsProbableEmails"/> (un
    /// playbook silenziosamente permissivo sarebbe peggio di uno silenziosamente restrittivo).
    /// </summary>
    public static bool RequiresRispostaForDossierCompleto(string? contentJson)
    {
        if (string.IsNullOrWhiteSpace(contentJson))
        {
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(contentJson);
            if (!document.RootElement.TryGetProperty("soglie", out var soglie) || soglie.ValueKind != JsonValueKind.Object)
            {
                return true;
            }
            if (!soglie.TryGetProperty("dossier_completo_solo_dopo_risposta", out var flag))
            {
                return true;
            }
            return flag.ValueKind != JsonValueKind.False;
        }
        catch (JsonException)
        {
            return true;
        }
    }

    /// <summary>
    /// <c>soglie.fit_score_minimo_per_dossier_medio</c>, default 60. Letta ed esposta
    /// per completezza dello schema; **nessun punto di enforcement la usa oggi** — il testo del task
    /// non descrive dove applicarla (solo la regola Completo/Risposto ha un criterio di accettazione
    /// letterale) e i criteri di accettazione non la esercitano: dichiarato invece di indovinare un
    /// punto di blocco non richiesto.
    /// </summary>
    public static int GetFitScoreMinimoPerDossierMedio(string? contentJson)
    {
        const int defaultValue = 60;
        if (string.IsNullOrWhiteSpace(contentJson))
        {
            return defaultValue;
        }

        try
        {
            using var document = JsonDocument.Parse(contentJson);
            if (document.RootElement.TryGetProperty("soglie", out var soglie)
                && soglie.ValueKind == JsonValueKind.Object
                && soglie.TryGetProperty("fit_score_minimo_per_dossier_medio", out var value)
                && value.ValueKind == JsonValueKind.Number)
            {
                return value.GetInt32();
            }
        }
        catch (JsonException)
        {
            // valore di default sotto
        }

        return defaultValue;
    }
}
