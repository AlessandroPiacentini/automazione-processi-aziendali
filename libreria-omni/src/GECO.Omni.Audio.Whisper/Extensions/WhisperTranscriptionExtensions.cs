using GECO.Omni.Audio.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GECO.Omni.Audio.Whisper.Extensions;

/// <summary>Registrazione DI della trascrizione locale Whisper.</summary>
public static class WhisperTranscriptionExtensions
{
    /// <summary>Registra <see cref="WhisperAudioTranscriber"/> come <see cref="IAudioTranscriber"/> singleton.</summary>
    public static IServiceCollection AddWhisperTranscription(this IServiceCollection services, Action<WhisperOptions>? configure = null)
    {
        if (configure is not null)
        {
            services.Configure(configure);
        }
        else
        {
            services.AddOptions<WhisperOptions>();
        }

        services.TryAddSingleton<IAudioTranscriber, WhisperAudioTranscriber>();
        return services;
    }
}
