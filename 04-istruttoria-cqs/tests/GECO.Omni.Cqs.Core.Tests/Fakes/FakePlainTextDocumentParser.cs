using GECO.Omni.Memory;

namespace GECO.Omni.Cqs.Core.Tests.Fakes;

/// <summary>Fake di <see cref="IDocumentParser"/>: legge lo stream come testo UTF-8, senza normalizzazione. Sufficiente per i test dell'estrazione, che non esercitano il parsing reale (già coperto da <c>Memory.Documents.Parsers</c>).</summary>
internal sealed class FakePlainTextDocumentParser : IDocumentParser
{
    public bool CanParse(string mimeType) => true;

    public async Task<ParsedDocument> ParseAsync(Stream content, string? sourceUri = null, CancellationToken ct = default)
    {
        using var reader = new StreamReader(content, leaveOpen: true);
        var testo = await reader.ReadToEndAsync(ct);
        return new ParsedDocument(sourceUri ?? "documento", testo, [new DocumentSection(testo)]);
    }
}
