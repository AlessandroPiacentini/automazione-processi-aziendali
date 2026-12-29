using GECO.Omni.Istruttoria;
using System.Globalization;
using System.Text.Json;

namespace GECO.Omni.Cqs.Parita.Tests;

/// <summary>
/// Legge i file <c>*.gt.json</c> del corpus realistico (spec §6 — "estrattore stub"): valori di
/// campo già noti e corretti, usati al posto di una vera estrazione LLM per rendere il test di
/// parità deterministico e senza rete.
/// </summary>
internal static class GroundTruth
{
    /// <summary>Legge <c>{cartellaFascicolo}/{tipoDocumento}.gt.json</c> come coppie nome campo → valore (stringa, come lo produrrebbe un estrattore reale).</summary>
    public static IReadOnlyDictionary<string, string?> Leggi(string cartellaFascicolo, string tipoDocumento)
    {
        var percorso = Path.Combine(cartellaFascicolo, $"{tipoDocumento}.gt.json");
        using var stream = File.OpenRead(percorso);
        using var documento = JsonDocument.Parse(stream);

        var risultato = new Dictionary<string, string?>();
        foreach (var proprieta in documento.RootElement.EnumerateObject())
        {
            risultato[proprieta.Name] = proprieta.Value.ValueKind switch
            {
                JsonValueKind.String => proprieta.Value.GetString(),
                JsonValueKind.Number => proprieta.Value.GetDecimal().ToString(CultureInfo.InvariantCulture),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => null,
                _ => proprieta.Value.GetRawText(),
            };
        }

        return risultato;
    }
}
