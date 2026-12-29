using GECO.Corso.Infrastructure;
using GECO.Corso.Infrastructure.Video;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Web.Services;

/// <summary>Poster delle lezioni (un fotogramma per lezione, in VideoRoot/_poster/&lt;cartella&gt;.jpg). Se manca, la UI non mostra l'immagine.</summary>
public class PosterService(IOptions<CorsoOptions> opts)
{
    public string? Percorso(string? cartella)
        => VideoPathGuard.RisolviPoster(opts.Value.VideoRoot, cartella) is { } p && File.Exists(p) ? p : null;

    /// <summary>L'indirizzo usa il numero (come le altre pagine); il file si trova dalla cartella della lezione.</summary>
    /// <summary>
    /// L'indirizzo cambia quando cambia il file (parametro v = data di modifica): così una copertina nuova si vede subito
    /// anche se il browser teneva la vecchia in memoria. Il server ignora il parametro.
    /// </summary>
    public string? Url(string numero, string? cartella)
        => Percorso(cartella) is { } p ? $"/poster/{numero}?v={File.GetLastWriteTimeUtc(p).Ticks:x}" : null;
}
