using Microsoft.Extensions.DependencyInjection;

namespace GECO.Omni.Memory.Documents.Parsers;

/// <summary>
/// DI registration for all built-in <see cref="IDocumentParser"/> implementations.
/// </summary>
public static class DocumentParsersServiceExtensions
{
    /// <summary>
    /// Registers all five built-in parsers (plain text, Markdown, HTML, PDF, Word) as
    /// <see cref="IDocumentParser"/> services.
    /// </summary>
    public static IServiceCollection AddDocumentParsers(this IServiceCollection services)
    {
        services.AddSingleton<IDocumentParser, PlainTextDocumentParser>();
        services.AddSingleton<IDocumentParser, MarkdownDocumentParser>();
        services.AddSingleton<IDocumentParser, HtmlDocumentParser>();
        services.AddSingleton<IDocumentParser, PdfDocumentParser>();
        services.AddSingleton<IDocumentParser, WordDocumentParser>();
        return services;
    }
}
