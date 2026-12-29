using GECO.Omni.Cqs;

namespace GECO.Omni.Cqs.Core.Tests.Fakes;

/// <summary>Fake di <see cref="IDocumentExtractor"/> — registra se è stato chiamato, per verificare le decisioni di <see cref="MimeRoutingDocumentExtractor"/>.</summary>
internal sealed class FakeDocumentExtractor(IReadOnlyList<CampoEstratto>? campiFissi = null) : IDocumentExtractor
{
    public bool Chiamato { get; private set; }

    public Task<IReadOnlyList<CampoEstratto>> EstraiCampiAsync(
        Stream contenuto, TipoDocumento tipo, string documentoFonteId, string? nomeFile = null, CancellationToken ct = default)
    {
        Chiamato = true;
        return Task.FromResult(campiFissi ?? (IReadOnlyList<CampoEstratto>)[]);
    }
}
