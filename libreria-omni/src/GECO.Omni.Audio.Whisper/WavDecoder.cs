namespace GECO.Omni.Audio.Whisper;

/// <summary>PCM decodificato da un contenitore RIFF/WAVE (solo campioni a 16 bit, gli altri formati non sono supportati).</summary>
internal readonly record struct DecodedPcm(short[] Samples, int SampleRate, int Channels);

/// <summary>
/// Parser RIFF/WAVE minimale: scorre i chunk per id/dimensione (non assume un ordine fisso fmt/data),
/// così da tollerare i chunk aggiuntivi (es. <c>fact</c>, <c>LIST</c>) che diversi encoder (incluso
/// <c>System.Speech.Synthesis.SpeechSynthesizer</c>) possono inserire.
/// </summary>
internal static class WavDecoder
{
    public static DecodedPcm Decode(Stream wavStream)
    {
        using var reader = new BinaryReader(wavStream, System.Text.Encoding.ASCII, leaveOpen: true);

        if (new string(reader.ReadChars(4)) != "RIFF")
        {
            throw new InvalidDataException("Flusso non riconosciuto come WAV (chunk 'RIFF' mancante).");
        }

        reader.ReadInt32(); // dimensione file, non usata
        if (new string(reader.ReadChars(4)) != "WAVE")
        {
            throw new InvalidDataException("Flusso non riconosciuto come WAV (chunk 'WAVE' mancante).");
        }

        short channels = 1;
        var sampleRate = 16000;
        short bitsPerSample = 16;
        byte[]? data = null;

        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            var chunkId = new string(reader.ReadChars(4));
            var chunkSize = reader.ReadInt32();

            if (chunkId == "fmt ")
            {
                reader.ReadInt16(); // audioFormat
                channels = reader.ReadInt16();
                sampleRate = reader.ReadInt32();
                reader.ReadInt32(); // byteRate
                reader.ReadInt16(); // blockAlign
                bitsPerSample = reader.ReadInt16();
                var remaining = chunkSize - 16;
                if (remaining > 0)
                {
                    reader.ReadBytes(remaining);
                }
            }
            else if (chunkId == "data")
            {
                data = reader.ReadBytes(chunkSize);
            }
            else
            {
                reader.ReadBytes(chunkSize);
            }

            if (chunkSize % 2 == 1 && reader.BaseStream.Position < reader.BaseStream.Length)
            {
                reader.ReadByte(); // padding byte sui chunk di dimensione dispari
            }
        }

        if (data is null)
        {
            throw new InvalidDataException("WAV senza chunk 'data'.");
        }

        if (bitsPerSample != 16)
        {
            throw new NotSupportedException($"Formato WAV a {bitsPerSample} bit non supportato (atteso 16 bit).");
        }

        var samples = new short[data.Length / 2];
        Buffer.BlockCopy(data, 0, samples, 0, samples.Length * 2);

        return new DecodedPcm(samples, sampleRate, Math.Max(channels, (short)1));
    }
}
