using GECO.Omni.Cqs.Core.Validazione;
using Xunit;
using Xunit.Abstractions;

namespace GECO.Omni.Cqs.Core.Tests.Validazione;

/// <summary>
/// Test deterministici (bitmap sintetiche, zero LLM) + calibrazione sul corpus reale D3/D4 (R4
/// punto 2, §4.4: «non si insegue l'accuratezza sulle foto pessime, si progetta attorno al
/// confine»). Le soglie di default in <see cref="QualitaImmagineOptions"/> sono scelte qui: devono
/// far passare tutto D3 e D4 leggera/media, rifiutare D4 forte — vedi
/// <see cref="Gate_calibrato_su_D3_D4_passa_D3_e_D4_leggera_media_rifiuta_D4_forte"/>.
/// </summary>
public class QualitaImmagineTests(ITestOutputHelper output)
{
    private static readonly string CorpusD3 = Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus", "D3", "degradate");
    private static readonly string CorpusD4 = Path.Combine(TrovaRepoRoot(), "data", "cqs-demo", "corpus", "D4", "degradate");

    [Fact]
    public void Immagine_vuota_viene_rifiutata()
    {
        var esito = QualitaImmagine.Valuta([], new QualitaImmagineOptions());

        Assert.False(esito.Sufficiente);
        Assert.Contains("non decodificabile", esito.Motivo);
    }

    [Fact]
    public void Immagine_piccola_e_nitida_viene_rifiutata_solo_per_risoluzione()
    {
        var bytes = GeneraScacchieraJpeg(larghezza: 100, altezza: 100, dimensioneQuadro: 4);

        var esito = QualitaImmagine.Valuta(bytes, new QualitaImmagineOptions());

        Assert.False(esito.Sufficiente);
        Assert.Contains("risoluzione insufficiente", esito.Motivo);
        // Una scacchiera ad alto contrasto è nitida per costruzione: non deve fallire anche per sfocatura.
        Assert.DoesNotContain("sfocata", esito.Motivo);
    }

    [Fact]
    public void Immagine_grande_ma_uniforme_viene_rifiutata_per_sfocatura()
    {
        var bytes = GeneraTintaUnitaJpeg(larghezza: 800, altezza: 800);

        var esito = QualitaImmagine.Valuta(bytes, new QualitaImmagineOptions());

        Assert.False(esito.Sufficiente);
        Assert.Contains("sfocata", esito.Motivo);
    }

    [Fact]
    public void Strisce_orizzontali_grandi_e_nitide_non_skewate_superano_il_gate()
    {
        // Strisce orizzontali (non una scacchiera: un pattern a griglia periodico confonde la ricerca
        // per profilo di proiezione con falsi massimi di varianza a più angoli — moiré, non skew
        // reale) — proxy più realistico di una pagina di testo ben allineata.
        var bytes = GeneraStrisceOrizzontaliJpeg(larghezza: 900, altezza: 900, spessoreStriscia: 10);

        var esito = QualitaImmagine.Valuta(bytes, new QualitaImmagineOptions());

        Assert.True(esito.Sufficiente, esito.Motivo);
    }

    /// <summary>
    /// Calibrazione reale (non un segnale sintetico): misura il gate sulle 24 immagini committate
    /// di D3/D4 e verifica che le soglie di default separino correttamente i due estremi che contano
    /// per la decisione R4 punto 1 — D3 (tutte) e D4 leggera/media devono passare, D4 forte deve
    /// essere rifiutata. Le severità intermedie non hanno una soglia di valore imposta dal piano: qui
    /// si misura e si riporta (stesso principio di R4 punto 1), il taglio netto è solo su D4/forte.
    /// </summary>
    [Fact]
    public void Gate_calibrato_su_D3_D4_passa_D3_e_D4_leggera_media_rifiuta_D4_forte()
    {
        var opzioni = new QualitaImmagineOptions();
        var righe = new List<string> { "file\tsufficiente\tvarLaplaciana\tlarghezza\taltezza\tskew\tmotivo" };

        var falliteD3 = new List<string>();
        foreach (var file in Directory.GetFiles(CorpusD3, "*.jpg").OrderBy(f => f))
        {
            var esito = QualitaImmagine.Valuta(File.ReadAllBytes(file), opzioni);
            righe.Add(Riga(file, esito));
            if (!esito.Sufficiente)
                falliteD3.Add(Path.GetFileName(file));
        }

        var falliteLeggeraMedia = new List<string>();
        var accettateForte = new List<string>();
        foreach (var file in Directory.GetFiles(CorpusD4, "*.jpg").OrderBy(f => f))
        {
            var esito = QualitaImmagine.Valuta(File.ReadAllBytes(file), opzioni);
            righe.Add(Riga(file, esito));
            var nome = Path.GetFileName(file);
            if (nome.Contains("-forte"))
            {
                if (esito.Sufficiente)
                    accettateForte.Add(nome);
            }
            else if (!esito.Sufficiente)
            {
                falliteLeggeraMedia.Add(nome);
            }
        }

        output.WriteLine(string.Join('\n', righe));

        Assert.True(falliteD3.Count == 0, $"D3 rifiutate (non dovrebbero): {string.Join(", ", falliteD3)}");
        Assert.True(falliteLeggeraMedia.Count == 0, $"D4 leggera/media rifiutate (non dovrebbero): {string.Join(", ", falliteLeggeraMedia)}");
        Assert.True(accettateForte.Count == 0, $"D4 forte accettate (dovrebbero essere rifiutate): {string.Join(", ", accettateForte)}");
    }

    private static string Riga(string file, EsitoQualitaImmagine esito) =>
        $"{Path.GetFileName(file)}\t{esito.Sufficiente}\t{esito.VarianzaLaplaciana:F1}\t{esito.Larghezza}\t{esito.Altezza}\t{esito.SkewStimatoGradi:F1}\t{esito.Motivo}";

    private static byte[] GeneraScacchieraJpeg(int larghezza, int altezza, int dimensioneQuadro)
    {
        using var bitmap = new SkiaSharp.SKBitmap(larghezza, altezza);
        for (var y = 0; y < altezza; y++)
        for (var x = 0; x < larghezza; x++)
        {
            var chiaro = (x / dimensioneQuadro + y / dimensioneQuadro) % 2 == 0;
            bitmap.SetPixel(x, y, chiaro ? SkiaSharp.SKColors.White : SkiaSharp.SKColors.Black);
        }
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    private static byte[] GeneraStrisceOrizzontaliJpeg(int larghezza, int altezza, int spessoreStriscia)
    {
        using var bitmap = new SkiaSharp.SKBitmap(larghezza, altezza);
        for (var y = 0; y < altezza; y++)
        {
            var chiaro = (y / spessoreStriscia) % 2 == 0;
            for (var x = 0; x < larghezza; x++)
                bitmap.SetPixel(x, y, chiaro ? SkiaSharp.SKColors.White : SkiaSharp.SKColors.Black);
        }
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    private static byte[] GeneraTintaUnitaJpeg(int larghezza, int altezza)
    {
        using var bitmap = new SkiaSharp.SKBitmap(larghezza, altezza);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap))
            canvas.Clear(new SkiaSharp.SKColor(128, 128, 128));
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    private static string TrovaRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GECO.Omni.Cqs.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }
}
