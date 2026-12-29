namespace GECO.Omni.Audio.Whisper;

/// <summary>Incapsula PCM16 raw (formato prodotto da <c>IAudioCapture</c>) in un contenitore RIFF/WAVE minimale.</summary>
internal static class WavEncoder
{
    private const int BitsPerSample = 16;

    public static MemoryStream WrapPcm16Mono(byte[] pcmData, int sampleRate)
    {
        var stream = new MemoryStream();
        var byteRate = sampleRate * BitsPerSample / 8;
        var blockAlign = (short)(BitsPerSample / 8);

        using (var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            writer.Write("RIFF"u8);
            writer.Write(36 + pcmData.Length);
            writer.Write("WAVE"u8);

            writer.Write("fmt "u8);
            writer.Write(16);
            writer.Write((short)1); // PCM
            writer.Write((short)1); // mono
            writer.Write(sampleRate);
            writer.Write(byteRate);
            writer.Write(blockAlign);
            writer.Write((short)BitsPerSample);

            writer.Write("data"u8);
            writer.Write(pcmData.Length);
            writer.Write(pcmData);
        }

        stream.Position = 0;
        return stream;
    }
}
