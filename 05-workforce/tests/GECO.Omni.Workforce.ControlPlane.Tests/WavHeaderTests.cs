using System.Buffers.Binary;
using Xunit;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>Il WAV che ffmpeg scrive su una pipe ha lunghezze «sconosciute» (0xFFFFFFFF): senza correzione il decodificatore fallisce con <c>count = -1</c>.</summary>
public sealed class WavHeaderTests
{
    private static byte[] StreamedWav(int dataBytes, bool extraChunkBeforeData = false)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(0xFFFFFFFFu); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16u); w.Write((ushort)1); w.Write((ushort)1); w.Write(16000u); w.Write(32000u); w.Write((ushort)2); w.Write((ushort)16);
        if (extraChunkBeforeData)
        {
            w.Write("LIST"u8); w.Write(5u); w.Write(new byte[] { 1, 2, 3, 4, 5, 0 }); // 5 byte + 1 di allineamento
        }
        w.Write("data"u8); w.Write(0xFFFFFFFFu); w.Write(new byte[dataBytes]);
        return ms.ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Le_lunghezze_dichiarate_diventano_quelle_vere(bool withListChunk)
    {
        var wav = StreamedWav(1000, withListChunk);

        WhisperVoiceTranscriber.FixStreamedWavHeader(wav);

        Assert.Equal((uint)(wav.Length - 8), BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(4, 4)));
        var dataOffset = withListChunk ? 36 + 8 + 6 : 36;
        Assert.Equal("data", System.Text.Encoding.ASCII.GetString(wav, dataOffset, 4));
        Assert.Equal(1000u, BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(dataOffset + 4, 4)));
    }

    [Fact]
    public void Un_file_che_non_e_un_wav_o_e_troncato_non_viene_toccato()
    {
        var notWav = System.Text.Encoding.UTF8.GetBytes("questo non è un file audio, e nemmeno un wav: solo testo lungo abbastanza");
        var copy = notWav.ToArray();
        WhisperVoiceTranscriber.FixStreamedWavHeader(notWav);
        Assert.Equal(copy, notWav);

        var truncated = StreamedWav(10)[..30];
        var before = truncated.ToArray();
        WhisperVoiceTranscriber.FixStreamedWavHeader(truncated);
        Assert.Equal(before, truncated);

        var tiny = new byte[10];
        WhisperVoiceTranscriber.FixStreamedWavHeader(tiny); // non lancia
    }
}
