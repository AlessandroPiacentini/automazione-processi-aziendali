using System.Globalization;

namespace GECO.Omni.Cqs;

/// <summary>
/// Una singola incongruenza tra i valori dello stesso campo logico su due documenti della stessa
/// pratica — la versione strutturata di un esito di <see cref="CrossDocumentReconciler.Confronta"/>,
/// con riferimento diretto ai due <see cref="CampoEstratto"/> coinvolti così un chiamante può agire
/// su di essi (es. abbassarne la confidence), non solo loggare un messaggio.
/// </summary>
public sealed record IncongruenzaCrossDocumento(
    string NomeCampo,
    string DocumentoIdRiferimento, CampoEstratto CampoRiferimento,
    string DocumentoIdConfronto, CampoEstratto CampoConfronto,
    decimal ScostamentoRelativo, string Messaggio);

/// <summary>
/// Riscontro incrociato tra i valori dello stesso campo logico estratti da documenti diversi della
/// stessa pratica (FASE 3.3 del piano — es. reddito CU vs busta paga; poi R3 §4.3 punto 3: uno dei
/// tre segnali della confidence composita). Usa il nome del campo come chiave di join implicita (i
/// nomi sono condivisi tra schemi apposta, vedi <c>DocumentExtractionSchemas</c> in Cqs.Core); il
/// join esplicito per codice fiscale è a carico del chiamante nel selezionare i documenti della
/// stessa pratica.
///
/// Vive in Cqs.Abstractions, non Cqs.Core: è una funzione pura senza dipendenze (solo
/// <see cref="CampoEstratto"/>/<see cref="DocumentoPratica"/>, già qui), e <c>Cqs.Tools</c>
/// (ports-only, mai una dipendenza da Cqs.Core) ha bisogno di chiamarla direttamente da
/// <c>EstraiDocumentoTool</c> per applicare l'abbassamento di confidence in caso di disaccordo —
/// stesso principio già usato per <c>ICoerenzaDocumentaleGate</c>/<c>ICqsAuditTrail</c>/
/// <c>DocumentoIlleggibileException</c>.
/// </summary>
public static class CrossDocumentReconciler
{
    /// <summary>
    /// Confronta i valori numerici del campo <paramref name="nomeCampo"/> tra tutti i documenti che
    /// lo contengono e segnala le coppie il cui scostamento relativo supera
    /// <paramref name="tolleranzaRelativa"/> (default 5%). Campi non numerici o assenti sono ignorati.
    /// </summary>
    public static IReadOnlyList<string> Confronta(
        IReadOnlyList<DocumentoPratica> documenti, string nomeCampo, decimal tolleranzaRelativa = 0.05m) =>
        ConfrontaStrutturato(documenti, nomeCampo, tolleranzaRelativa).Select(i => i.Messaggio).ToList();

    /// <summary>Come <see cref="Confronta"/>, ma restituisce anche i due <see cref="CampoEstratto"/> coinvolti in ogni incongruenza (e il documento di provenienza di ciascuno), non solo il messaggio.</summary>
    public static IReadOnlyList<IncongruenzaCrossDocumento> ConfrontaStrutturato(
        IReadOnlyList<DocumentoPratica> documenti, string nomeCampo, decimal tolleranzaRelativa = 0.05m)
    {
        var valoriNumerici = documenti
            .SelectMany(documento => documento.Campi
                .Where(campo => campo.Nome == nomeCampo && campo.Valore is not null)
                .Select(campo => (Documento: documento, Campo: campo)))
            .Select(x => (x.Documento, x.Campo, Parsed: TryParseDecimal(x.Campo.Valore)))
            .Where(x => x.Parsed is not null)
            .Select(x => (x.Documento, x.Campo, Valore: x.Parsed!.Value))
            .ToList();

        if (valoriNumerici.Count < 2)
            return [];

        var incongruenze = new List<IncongruenzaCrossDocumento>();
        var riferimento = valoriNumerici[0];

        foreach (var altro in valoriNumerici.Skip(1))
        {
            var scostamento = riferimento.Valore == 0m
                ? (altro.Valore == 0m ? 0m : 1m)
                : Math.Abs(altro.Valore - riferimento.Valore) / Math.Abs(riferimento.Valore);

            if (scostamento > tolleranzaRelativa)
            {
                var messaggio =
                    $"Campo '{nomeCampo}' incoerente tra '{riferimento.Documento.Tipo}' ({riferimento.Valore:0.00}) " +
                    $"e '{altro.Documento.Tipo}' ({altro.Valore:0.00}): scostamento {scostamento:P1}, " +
                    $"sopra la tolleranza {tolleranzaRelativa:P0}.";

                incongruenze.Add(new IncongruenzaCrossDocumento(
                    nomeCampo,
                    riferimento.Documento.Id, riferimento.Campo,
                    altro.Documento.Id, altro.Campo,
                    scostamento, messaggio));
            }
        }

        return incongruenze;
    }

    private static decimal? TryParseDecimal(string? valore) =>
        decimal.TryParse(valore, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
}
