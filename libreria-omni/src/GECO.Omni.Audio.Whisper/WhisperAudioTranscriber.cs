using System.Text;
using GECO.Omni.Audio.Abstractions;
using GECO.Omni.Audio.Abstractions.Models;
using Microsoft.Extensions.Options;
using global::Whisper.net;
using global::Whisper.net.Ggml;

namespace GECO.Omni.Audio.Whisper;

/// <summary>
/// Trascrizione locale via whisper.net (T-09.2.2): nessuna chiamata di rete oltre il download del
/// modello (una tantum, poi cachato su disco — <see cref="WhisperOptions.ModelCacheDirectory"/>).
/// L'audio non lascia mai la macchina.
/// </summary>
public sealed class WhisperAudioTranscriber : IAudioTranscriber, IAsyncDisposable
{
    private readonly WhisperOptions _options;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private WhisperFactory? _factory;

    /// <summary>Crea il transcriber. Il modello viene caricato in modo pigro alla prima trascrizione.</summary>
    public WhisperAudioTranscriber(IOptions<WhisperOptions> options)
    {
        _options = options.Value;
    }

    /// <inheritdoc />
    public async Task<TranscriptionResult> TranscribeAsync(byte[] pcmData, TranscriptionOptions options, CancellationToken ct)
    {
        using var wavStream = WavEncoder.WrapPcm16Mono(pcmData, sampleRate: 16000);
        return await TranscribeAsync(wavStream, options, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<TranscriptionResult> TranscribeAsync(Stream audioStream, TranscriptionOptions options, CancellationToken ct)
    {
        var factory = await GetOrCreateFactoryAsync(ct).ConfigureAwait(false);
        var language = options.Language ?? _options.Language;

        var builder = factory.CreateBuilder().WithLanguage(language);
        if (_options.Translate)
        {
            builder = builder.WithTranslate();
        }

        using var processor = builder.Build();

        // whisper.net non ricampiona: normalizziamo sempre a 16kHz mono, qualunque sia il WAV in ingresso
        // (WhisperVerify: un WAV SAPI a 22050Hz lanciava NotSupportedWaveException prima di questo fix).
        using var normalizedStream = WavNormalizer.NormalizeTo16kHzMono(audioStream);

        var textBuilder = new StringBuilder();
        string? detectedLanguage = null;
        var duration = TimeSpan.Zero;

        await foreach (var segment in processor.ProcessAsync(normalizedStream, ct).ConfigureAwait(false))
        {
            if (textBuilder.Length > 0)
            {
                textBuilder.Append(' ');
            }

            textBuilder.Append(segment.Text.Trim());
            detectedLanguage ??= segment.Language;
            duration = segment.End;
        }

        return new TranscriptionResult(textBuilder.ToString(), detectedLanguage ?? language, Confidence: null, duration);
    }

    private async Task<WhisperFactory> GetOrCreateFactoryAsync(CancellationToken ct)
    {
        if (_factory is not null)
        {
            return _factory;
        }

        await _initLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_factory is not null)
            {
                return _factory;
            }

            var modelPath = _options.ModelPath ?? await EnsureModelDownloadedAsync(ct).ConfigureAwait(false);
            _factory = WhisperFactory.FromPath(modelPath);
            return _factory;
        }
        finally
        {
            _initLock.Release();
        }
    }

    private async Task<string> EnsureModelDownloadedAsync(CancellationToken ct)
    {
        var ggmlType = ParseGgmlType(_options.ModelSize);
        var modelPath = Path.Combine(_options.ModelCacheDirectory, $"ggml-{_options.ModelSize}.bin");

        if (!File.Exists(modelPath))
        {
            Directory.CreateDirectory(_options.ModelCacheDirectory);
            using var modelStream = await WhisperGgmlDownloader.Default.GetGgmlModelAsync(ggmlType, cancellationToken: ct).ConfigureAwait(false);
            await using var fileWriter = File.OpenWrite(modelPath);
            await modelStream.CopyToAsync(fileWriter, ct).ConfigureAwait(false);
        }

        return modelPath;
    }

    private static GgmlType ParseGgmlType(string modelSize) => modelSize.ToLowerInvariant() switch
    {
        "tiny" => GgmlType.Tiny,
        "base" => GgmlType.Base,
        "small" => GgmlType.Small,
        "medium" => GgmlType.Medium,
        "large" => GgmlType.LargeV3,
        _ => throw new ArgumentOutOfRangeException(nameof(modelSize), modelSize, "Dimensione modello Whisper non riconosciuta (attesi: tiny/base/small/medium/large)."),
    };

    /// <summary>Rilascia il modello Whisper caricato in memoria, se presente.</summary>
    public ValueTask DisposeAsync()
    {
        _factory?.Dispose();
        _initLock.Dispose();
        return ValueTask.CompletedTask;
    }
}
