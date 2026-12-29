namespace GECO.Omni.Audio.Whisper;

/// <summary>
/// Normalizza un WAV arbitrario (qualunque sample rate/numero di canali, 16 bit) al formato richiesto
/// da whisper.net: 16kHz mono. whisper.net stesso <b>non</b> ricampiona — un WAV a sample rate diverso
/// lancia <c>NotSupportedWaveException</c> — quindi questo passaggio non è opzionale per l'overload
/// <c>TranscribeAsync(Stream, TranscriptionOptions, CancellationToken)</c>, che può ricevere WAV da
/// sorgenti esterne (es. <c>System.Speech.Synthesis.SpeechSynthesizer</c>, che sintetizza tipicamente
/// a 22050Hz). Il percorso <c>byte[] pcmData</c> produce già 16kHz mono via <see cref="WavEncoder"/> e
/// non richiede questo passaggio.
/// </summary>
internal static class WavNormalizer
{
    private const int TargetSampleRate = 16000;

    public static MemoryStream NormalizeTo16kHzMono(Stream wavStream)
    {
        var decoded = WavDecoder.Decode(wavStream);
        var mono = DownmixToMono(decoded.Samples, decoded.Channels);
        var resampled = decoded.SampleRate == TargetSampleRate ? mono : Resample(mono, decoded.SampleRate, TargetSampleRate);

        var bytes = new byte[resampled.Length * 2];
        Buffer.BlockCopy(resampled, 0, bytes, 0, bytes.Length);
        return WavEncoder.WrapPcm16Mono(bytes, TargetSampleRate);
    }

    private static short[] DownmixToMono(short[] samples, int channels)
    {
        if (channels <= 1)
        {
            return samples;
        }

        var frameCount = samples.Length / channels;
        var mono = new short[frameCount];
        for (var frame = 0; frame < frameCount; frame++)
        {
            var sum = 0;
            for (var channel = 0; channel < channels; channel++)
            {
                sum += samples[(frame * channels) + channel];
            }

            mono[frame] = (short)(sum / channels);
        }

        return mono;
    }

    private static short[] Resample(short[] samples, int sourceRate, int targetRate)
    {
        if (samples.Length == 0)
        {
            return samples;
        }

        var targetLength = (int)((long)samples.Length * targetRate / sourceRate);
        var resampled = new short[targetLength];
        var ratio = (double)(samples.Length - 1) / Math.Max(targetLength - 1, 1);

        for (var i = 0; i < targetLength; i++)
        {
            var sourcePosition = i * ratio;
            var lowerIndex = (int)sourcePosition;
            var upperIndex = Math.Min(lowerIndex + 1, samples.Length - 1);
            var fraction = sourcePosition - lowerIndex;
            resampled[i] = (short)((samples[lowerIndex] * (1 - fraction)) + (samples[upperIndex] * fraction));
        }

        return resampled;
    }
}
