using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Infrastructure.Content;

/// <summary>Dove stanno i file di una lezione. Tutto passa da qui: la cartella è validata e non esce mai dalle radici.</summary>
public partial class PercorsiLezione(IOptions<CorsoOptions> opts)
{
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,59}$")]
    private static partial Regex CartellaValida();

    public static bool CartellaOk(string? cartella) => cartella is not null && CartellaValida().IsMatch(cartella) && !cartella.Contains("..");

    private string Sotto(string radice, params string[] parti)
    {
        var r = Path.GetFullPath(radice);
        var full = Path.GetFullPath(Path.Combine([r, .. parti]));
        if (!full.StartsWith(r + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Percorso fuori dalla cartella consentita.");
        return full;
    }

    public string VideoDir(string cartella) => Sotto(opts.Value.VideoRoot, Controlla(cartella));
    public string PosterFile(string cartella) => Sotto(opts.Value.VideoRoot, "_poster", Controlla(cartella) + ".jpg");
    [GeneratedRegex(@"^[a-z0-9]{6,24}\.(jpg|png|webp)$")]
    private static partial Regex CopertinaValida();

    public static bool CopertinaOk(string? nome) => nome is not null && CopertinaValida().IsMatch(nome);
    public string CopertinaFile(string nome)
        => Sotto(opts.Value.VideoRoot, "_copertine", CopertinaOk(nome) ? nome : throw new InvalidOperationException("Nome della copertina non valido."));
    public string AllegatiDir(string cartella) => Sotto(opts.Value.AllegatiRoot, Controlla(cartella));
    public string AllegatoFile(string cartella, string nome) => Sotto(opts.Value.AllegatiRoot, Controlla(cartella), nome);
    public string LavoroDir(Guid lezioneId) => Sotto(opts.Value.LavoroRoot, lezioneId.ToString("N"));
    public string TmpVideo(Guid lavorazioneId) => Sotto(opts.Value.VideoRoot, ".in-" + lavorazioneId.ToString("N"));
    public string OldVideo(Guid lavorazioneId) => Sotto(opts.Value.VideoRoot, ".old-" + lavorazioneId.ToString("N"));

    private static string Controlla(string cartella)
        => CartellaOk(cartella) ? cartella : throw new InvalidOperationException("Cartella della lezione non valida.");
}
