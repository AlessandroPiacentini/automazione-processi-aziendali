using System.Text;
using GECO.Corso.Import;

namespace GECO.Corso.UnitTests.Import;

public class SrtToVttTests
{
    [Fact]
    public void Converte_header_timestamp_e_toglie_indici()
    {
        var srt = "1\n00:00:01,500 --> 00:00:03,250\nCiao a tutti\n\n2\n00:00:04,000 --> 00:00:05,000\nSecondo\n";
        var vtt = SrtToVtt.Convert(srt);
        Assert.Equal("WEBVTT\n\n00:00:01.500 --> 00:00:03.250\nCiao a tutti\n\n00:00:04.000 --> 00:00:05.000\nSecondo\n", vtt);
    }

    [Fact]
    public void Toglie_BOM_e_normalizza_CRLF_e_CR()
    {
        var srt = "﻿1\r\n00:00:01,000 --> 00:00:02,000\r\nUno\r\n\r\n2\r00:00:03,000 --> 00:00:04,000\rDue\r";
        var vtt = SrtToVtt.Convert(srt);
        Assert.StartsWith("WEBVTT\n\n", vtt);
        Assert.DoesNotContain('\r', vtt);
        Assert.DoesNotContain('﻿', vtt);
        Assert.Contains("00:00:01.000 --> 00:00:02.000\nUno\n", vtt);
        Assert.Contains("00:00:03.000 --> 00:00:04.000\nDue\n", vtt);
    }

    [Fact]
    public void Cue_su_piu_righe_e_virgole_nel_testo_restano_intatte()
    {
        var srt = "1\n00:00:01,000 --> 00:00:02,000\nPrima riga, con virgola\nSeconda riga, 12,5 e 00:00:09,999 nel testo\n";
        var vtt = SrtToVtt.Convert(srt);
        Assert.Contains("Prima riga, con virgola\nSeconda riga, 12,5 e 00:00:09,999 nel testo\n", vtt);
        Assert.Contains("00:00:01.000 --> 00:00:02.000", vtt);
    }

    [Fact]
    public void Numero_nel_testo_non_viene_scambiato_per_indice()
    {
        var srt = "1\n00:00:01,000 --> 00:00:02,000\nvalore\n42\n\n2\n00:00:03,000 --> 00:00:04,000\nfine\n";
        var vtt = SrtToVtt.Convert(srt);
        Assert.Contains("valore\n42\n", vtt);
    }

    [Fact]
    public void File_scritto_in_UTF8_senza_BOM()
    {
        using var tmp = new TempDir();
        var srt = tmp.Touch("a.srt", "﻿1\n00:00:01,000 --> 00:00:02,000\nCaffè è più\n");
        var vtt = tmp.Combine("a.vtt");
        SrtToVtt.ConvertFile(srt, vtt);
        var bytes = File.ReadAllBytes(vtt);
        Assert.Equal((byte)'W', bytes[0]);
        Assert.Contains("Caffè è più", Encoding.UTF8.GetString(bytes));
    }
}
