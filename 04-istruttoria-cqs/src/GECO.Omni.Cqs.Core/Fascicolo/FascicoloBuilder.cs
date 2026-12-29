using System.Text.Json;

namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Assembla il fascicolo di una pratica nel formato della coda di destinazione (FASE 7.1 del
/// piano), a partire dai documenti e dai campi già estratti. <b>Non</b> include ancora l'esito delle
/// verifiche (quota cedibile, completezza, coerenza, AML): quei risultati non sono persistiti da
/// nessuna parte accessibile a questo componente — <see cref="IPraticaStore"/> conosce solo
/// <see cref="Pratica"/> e i suoi documenti. Prossimo passo naturale se serve: un modo per
/// persistere l'ultimo esito di ogni verifica contro la pratica.
/// </summary>
public sealed class FascicoloBuilder : IFascicoloBuilder
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    /// <inheritdoc/>
    public Task<FascicoloResult> GeneraAsync(Pratica pratica, CancellationToken ct = default)
    {
        var coda = CodaPerPlatea(pratica.Platea);

        var payload = new
        {
            praticaId = pratica.Id,
            tenantId = pratica.TenantId,
            platea = pratica.Platea.ToString(),
            coda,
            generatoIl = DateTimeOffset.UtcNow,
            documenti = pratica.Documenti.Select(d => new
            {
                id = d.Id,
                tipo = d.Tipo.ToString(),
                nomeFile = d.NomeFile,
                campi = d.Campi.Select(c => new { c.Nome, c.Valore, c.Confidence, c.DocumentoFonteId, c.Nota }),
            }),
        };

        var contenutoJson = JsonSerializer.Serialize(payload, JsonOptions);
        var documentiInclusi = pratica.Documenti.Select(d => d.Id).ToList();

        return Task.FromResult(new FascicoloResult(pratica.Id, coda, contenutoJson, documentiInclusi));
    }

    /// <summary>Mappa la platea alla coda gestionale di destinazione (§2 documento sorgente).</summary>
    private static string CodaPerPlatea(Platea platea) => platea switch
    {
        Platea.DipendentePrivato => "privato",
        Platea.DipendentePubblicoNoiPA => "noipa",
        Platea.PensionatoInps => "inps",
        _ => throw new ArgumentOutOfRangeException(nameof(platea), platea, "Platea non gestita."),
    };
}
