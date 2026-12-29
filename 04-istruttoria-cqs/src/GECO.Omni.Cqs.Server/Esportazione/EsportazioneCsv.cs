using System.Globalization;
using System.Text;
using GECO.Omni.Cqs.Server.Pratiche;

namespace GECO.Omni.Cqs.Server.Esportazione;

/// <summary>
/// F3.6, docs/architettura/api-integrazione.md §7 ("Esportazioni aggiuntive: CSV 'una riga per pratica' con le colonne
/// principali, per chi integra via file") — nessuna colonna d'esito: un elenco di pratiche non porta
/// con sé l'ultimo esito senza una query aggiuntiva per riga (N+1) che qui non si è scelto di pagare;
/// chi vuole l'esito lo legge da <c>GET /pratiche/{id}/esito</c>, dichiarato.
/// </summary>
public static class EsportazioneCsv
{
    private static readonly string[] Intestazione =
    [
        "id", "riferimento_esterno", "definizione_id", "variante", "variante_origine",
        "stato", "data_istruttoria", "creata_il", "creata_da", "numero_documenti",
    ];

    public static string Pratiche(IReadOnlyList<PraticaDto> pratiche)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(',', Intestazione));
        foreach (var p in pratiche)
        {
            sb.AppendLine(string.Join(',',
                Campo(p.Id), Campo(p.RiferimentoEsterno), Campo(p.DefinizioneId), Campo(p.Variante), Campo(p.VarianteOrigine),
                Campo(p.Stato), Campo(p.DataIstruttoria.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                Campo(p.CreataIl.ToString("O", CultureInfo.InvariantCulture)), Campo(p.CreataDa),
                Campo(p.Documenti.Count(d => d.Stato == "attivo").ToString(CultureInfo.InvariantCulture))));
        }
        return sb.ToString();
    }

    /// <summary>RFC 4180: virgolette raddoppiate, campo fra virgolette se contiene virgola/virgolette/a-capo.</summary>
    private static string Campo(string? valore)
    {
        if (string.IsNullOrEmpty(valore)) return "";
        var vaVirgolettato = valore.Contains(',') || valore.Contains('"') || valore.Contains('\n') || valore.Contains('\r');
        var scappato = valore.Replace("\"", "\"\"");
        return vaVirgolettato ? $"\"{scappato}\"" : scappato;
    }
}
