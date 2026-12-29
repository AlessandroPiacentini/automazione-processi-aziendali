using GECO.Corso.Import;

namespace GECO.Corso.UnitTests.Import;

public class SlugifierTests
{
    [Theory]
    [InlineData("1.3 - Progetto calcolatrice.zip", "progetto-calcolatrice.zip")]
    [InlineData("1.3 - Appunti.pdf", "appunti.pdf")]
    [InlineData("P.1 - Più qualità, già pronto.PDF", "piu-qualita-gia-pronto.pdf")]
    [InlineData("2.1 - Dati   &  Report (v2).zip", "dati-report-v2.zip")]
    [InlineData("senza prefisso.pdf", "senza-prefisso.pdf")]
    public void Slug_ascii_con_estensione(string input, string expected) =>
        Assert.Equal(expected, Slugifier.SlugFileName(input));

    [Fact]
    public void Prefisso_tolto_per_il_nome_di_download() =>
        Assert.Equal("Progetto calcolatrice.zip", Slugifier.StripLessonPrefix("1.3 - Progetto calcolatrice.zip"));
}

public class LessonFolderParserTests
{
    private static TempDir BuildTree()
    {
        var t = new TempDir();
        // Modulo 1: lezione completa + zip
        t.Touch(@"Modulo 1 - Fondamenta\1.3 - Claude Code, il primo progetto\1.3 - Claude Code, il primo progetto.mp4");
        t.Touch(@"Modulo 1 - Fondamenta\1.3 - Claude Code, il primo progetto\1.3 - Claude Code, il primo progetto.srt");
        t.Touch(@"Modulo 1 - Fondamenta\1.3 - Claude Code, il primo progetto\1.3 - Appunti.pdf");
        t.Touch(@"Modulo 1 - Fondamenta\1.3 - Claude Code, il primo progetto\1.3 - Progetto calcolatrice.zip");
        // Modulo 0: senza pdf
        t.Touch(@"Modulo 0 - Introduzione\0.1 - Il corso\0.1 - Il corso.mp4");
        t.Touch(@"Modulo 0 - Introduzione\0.1 - Il corso\0.1 - Il corso.srt");
        // Modulo P e avanzato
        t.Touch(@"Modulo P - Il primo cliente\P.1 - Cosa vendi\P.1 - Cosa vendi.mp4");
        t.Touch(@"Modulo 5 - Consulenza (Avanzato)\5.1 - Analisi\5.1 - Analisi.mp4");
        // Cartella vuota
        t.Dir(@"Modulo 3 - Integrazioni\3.1 - Email");
        // Solo allegati
        t.Touch(@"Modulo 4 - Produzione\4.1 - MCP\4.1 - Appunti.pdf");
        // Cartelle da saltare
        t.Touch(@"_organici\9.9 - Roba\9.9 - Roba.mp4");
        t.Touch(@"Modulo 1 - Fondamenta\_bozze\1.9 - Bozza\1.9 - Bozza.mp4");
        return t;
    }

    [Fact]
    public void Scansione_completa_in_ordine_naturale()
    {
        using var t = BuildTree();
        var lessons = LessonFolderParser.Scan(t.Path);
        Assert.Equal(["0.1", "1.3", "4.1", "5.1", "P.1"], lessons.Select(l => l.Number).ToArray());
    }

    [Fact]
    public void Modulo_avanzato_senza_suffisso_nel_titolo()
    {
        using var t = BuildTree();
        var l = LessonFolderParser.Scan(t.Path).Single(x => x.Number == "5.1");
        Assert.True(l.ModuleAdvanced);
        Assert.Equal("Consulenza", l.ModuleTitle);
        Assert.Equal("5", l.ModuleCode);
        var p = LessonFolderParser.Scan(t.Path).Single(x => x.Number == "P.1");
        Assert.Equal("P", p.ModuleCode);
        Assert.False(p.ModuleAdvanced);
    }

    [Fact]
    public void Lezione_completa_mp4_srt_appunti_e_zip()
    {
        using var t = BuildTree();
        var l = LessonFolderParser.Scan(t.Path).Single(x => x.Number == "1.3");
        Assert.Equal("Claude Code, il primo progetto", l.Title);
        Assert.EndsWith(".mp4", l.Mp4Path);
        Assert.EndsWith(".srt", l.SrtPath);
        Assert.Equal(2, l.Attachments.Count);
        var notes = l.Attachments[0];
        Assert.True(notes.IsNotes);
        Assert.Equal("Appunti", notes.DisplayName);
        Assert.Equal("appunti.pdf", notes.Slug);
        var zip = l.Attachments[1];
        Assert.Equal("progetto-calcolatrice.zip", zip.Slug);
        Assert.Equal("Progetto calcolatrice.zip", zip.DownloadName);
        Assert.Equal("Progetto calcolatrice", zip.DisplayName);
    }

    [Fact]
    public void Lezione_senza_pdf_ha_zero_allegati()
    {
        using var t = BuildTree();
        var l = LessonFolderParser.Scan(t.Path).Single(x => x.Number == "0.1");
        Assert.Empty(l.Attachments);
        Assert.NotNull(l.Mp4Path);
    }

    [Fact]
    public void Cartella_di_soli_allegati_e_valida_senza_video()
    {
        using var t = BuildTree();
        var l = LessonFolderParser.Scan(t.Path).Single(x => x.Number == "4.1");
        Assert.Null(l.Mp4Path);
        Assert.Null(l.SrtPath);
        Assert.Single(l.Attachments);
    }

    [Fact]
    public void Cartelle_vuote_e_underscore_saltate()
    {
        using var t = BuildTree();
        var numbers = LessonFolderParser.Scan(t.Path).Select(l => l.Number).ToList();
        Assert.DoesNotContain("3.1", numbers);
        Assert.DoesNotContain("9.9", numbers);
        Assert.DoesNotContain("1.9", numbers);
    }

    [Fact]
    public void Slug_in_collisione_diventano_univoci()
    {
        using var t = new TempDir();
        t.Touch(@"Modulo 1 - A\1.1 - X\1.1 - X.mp4");
        t.Touch(@"Modulo 1 - A\1.1 - X\1.1 - Guida.pdf");
        t.Touch(@"Modulo 1 - A\1.1 - X\1.1 - Guida!.pdf");
        var l = LessonFolderParser.Scan(t.Path).Single();
        Assert.Equal(2, l.Attachments.Select(a => a.Slug).Distinct().Count());
    }

    [Fact]
    public void ParseOnly_ignora_maiuscole_e_spazi()
    {
        var only = LessonFolderParser.ParseOnly("2.3, p.1");
        Assert.NotNull(only);
        Assert.Contains("P.1", only!);
        Assert.Contains("2.3", only);
        Assert.Null(LessonFolderParser.ParseOnly(""));
    }

    [Fact]
    public void Il_modulo_V_Vendita_avanzata_si_riconosce_come_avanzato_e_va_dopo_il_P()
    {
        using var t = BuildTree();
        t.Touch(@"Modulo V - Vendita avanzata (Avanzato)\V.1 - Offerta e prezzo a valore\V.1 - Offerta e prezzo a valore.mp4");
        t.Touch(@"Modulo V - Vendita avanzata (Avanzato)\V.4 - Da un cliente a dieci\V.4 - Da un cliente a dieci.mp4");
        var lessons = LessonFolderParser.Scan(t.Path);

        Assert.Equal(["0.1", "1.3", "4.1", "5.1", "P.1", "V.1", "V.4"], lessons.Select(l => l.Number).ToArray());
        var v = lessons.Single(x => x.Number == "V.1");
        Assert.Equal("V", v.ModuleCode);
        Assert.Equal("Vendita avanzata", v.ModuleTitle);
        Assert.True(v.ModuleAdvanced);
        Assert.Equal("Offerta e prezzo a valore", v.Title);
    }

    [Fact]
    public void Le_cartelle_vuote_del_modulo_V_non_producono_lezioni()
    {
        using var t = BuildTree();
        Directory.CreateDirectory(System.IO.Path.Combine(t.Path, "Modulo V - Vendita avanzata (Avanzato)", "V.2 - Obiezioni e trattativa"));
        Assert.DoesNotContain(LessonFolderParser.Scan(t.Path), l => l.Number == "V.2");
    }

    [Theory]
    [InlineData("P.1", "V.1", -1)]
    [InlineData("V.1", "P.9", 1)]
    [InlineData("5.1", "V.1", -1)]
    [InlineData("V.2", "V.10", -1)]
    public void L_ordine_naturale_mette_le_lettere_dopo_i_numeri_in_ordine_alfabetico(string a, string b, int atteso)
        => Assert.Equal(atteso, Math.Sign(LessonFolderParser.CompareNumbers(a, b)));
}
