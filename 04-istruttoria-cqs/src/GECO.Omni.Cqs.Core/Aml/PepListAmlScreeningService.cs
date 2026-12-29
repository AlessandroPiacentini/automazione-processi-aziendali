using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Cqs.Core;

/// <summary>Una voce della lista PEP/sanzioni fittizia del demo.</summary>
internal sealed record PepListEntry(string Nominativo, string? CodiceFiscale, string Motivo, LivelloRischio Livello);

/// <summary>Formato del file <c>data/cqs-demo/liste/pep-test.json</c>.</summary>
internal sealed record PepListFile(string? Nota, List<PepListEntry> Voci);

/// <summary>
/// Screening AML/PEP (FASE 4.1 del piano). <b>Stub dimostrativo</b>: confronta il nominativo con una
/// lista JSON interamente fittizia — non è un provider AML reale, non usare in produzione.
/// </summary>
public sealed class PepListAmlScreeningService(
    AmlScreeningOptions? options = null,
    ILogger<PepListAmlScreeningService>? logger = null) : IAmlScreeningService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly AmlScreeningOptions _options = options ?? new AmlScreeningOptions();
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IReadOnlyList<PepListEntry>? _cache;

    /// <inheritdoc/>
    public async Task<AmlScreeningResult> VerificaAsync(string clienteId, string nominativoCompleto, CancellationToken ct = default)
    {
        var lista = await CaricaListaAsync(ct);
        var normalizzato = Normalizza(nominativoCompleto);

        var match = lista.FirstOrDefault(v => Normalizza(v.Nominativo) == normalizzato);

        return match is null
            ? new AmlScreeningResult(Match: false, MotivoMatch: null, Livello: LivelloRischio.Basso)
            : new AmlScreeningResult(Match: true, MotivoMatch: match.Motivo, Livello: match.Livello);
    }

    private async Task<IReadOnlyList<PepListEntry>> CaricaListaAsync(CancellationToken ct)
    {
        if (_cache is not null)
            return _cache;

        await _lock.WaitAsync(ct);
        try
        {
            if (_cache is not null)
                return _cache;

            if (!File.Exists(_options.PercorsoLista))
            {
                logger?.LogWarning(
                    "Lista PEP/sanzioni non trovata in {Percorso}: nessun match verrà mai segnalato.",
                    _options.PercorsoLista);
                _cache = [];
                return _cache;
            }

            await using var stream = File.OpenRead(_options.PercorsoLista);
            var file = await JsonSerializer.DeserializeAsync<PepListFile>(stream, JsonOptions, ct);
            _cache = file?.Voci ?? [];
            return _cache;
        }
        finally
        {
            _lock.Release();
        }
    }

    private static string Normalizza(string nominativo) => nominativo.Trim().ToUpperInvariant();
}
