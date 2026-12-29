using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GECO.Omni.Istruttoria.Tools;

/// <summary>Una registrazione di <see cref="ICalcoloDominio"/> per la stringa <c>calcoli[].riferimento</c> che deve risolvere — voce multipla (<see cref="Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton{T}(IServiceCollection, Func{IServiceProvider,T})"/>, collezionabile da <c>IEnumerable&lt;T&gt;</c>), mai risolta da sola.</summary>
internal sealed record RegistrazioneCalcoloDominio(string Riferimento, ICalcoloDominio Calcolo);

/// <summary>Stesso principio di <see cref="RegistrazioneCalcoloDominio"/>, per <see cref="IGeneratoreDocumento"/>/<c>output[].riferimento</c>.</summary>
internal sealed record RegistrazioneGeneratoreDocumento(string Riferimento, IGeneratoreDocumento Generatore);

/// <summary>
/// F2.8 (`07-roadmap-work-package.md`): registro DI dei calcolatori/generatori di dominio C#, al posto
/// di un dizionario costruito a mano nella composition root dell'host (come faceva
/// <c>App.IstruttoriaDemoWeb/Demo/DemoRuntime.Calcolatori()</c> prima di questo WP). Ogni chiamata ad
/// <see cref="AddCalcoloDominio{T}"/>/<see cref="AddGeneratoreDocumento{T}"/> registra il tipo generico
/// (se non già presente — un tipo può essere referenziato da più riferimenti, raro ma non vietato) e
/// una voce nel registro; il dizionario finale (<c>IReadOnlyDictionary&lt;string, ICalcoloDominio&gt;</c>/
/// <c>IReadOnlyDictionary&lt;string, IGeneratoreDocumento&gt;</c> — lo stesso tipo già consumato da
/// <c>PassoCalcoli</c>/<c>CalcoloRunner</c>/<c>OrchestratoreIstruttoria</c>) si costruisce pigramente,
/// la prima volta che qualcuno lo risolve: nessun ordine di chiamata da rispettare fra le
/// <c>Add*</c> e la registrazione del dizionario.
///
/// <b>Verifica all'avvio</b>: questi metodi registrano SOLO — non verificano che una definizione
/// referenzi esattamente questi riferimenti (quello lo fa <see cref="RegistroDominioValidator"/>,
/// Istruttoria.Abstractions, chiamato dall'host quando conosce sia la definizione sia il
/// <see cref="IServiceProvider"/> costruito).
/// </summary>
public static class RegistroDominioServiceExtensions
{
    /// <summary>Registra <typeparamref name="T"/> come <see cref="ICalcoloDominio"/> per <paramref name="riferimento"/> (lo stesso valore di <c>calcoli[].riferimento</c> nella definizione).</summary>
    public static IServiceCollection AddCalcoloDominio<T>(this IServiceCollection services, string riferimento) where T : class, ICalcoloDominio
    {
        services.TryAddSingleton<T>();
        services.AddSingleton(sp => new RegistrazioneCalcoloDominio(riferimento, sp.GetRequiredService<T>()));
        services.TryAddSingleton<IReadOnlyDictionary<string, ICalcoloDominio>>(sp =>
            sp.GetServices<RegistrazioneCalcoloDominio>().ToDictionary(r => r.Riferimento, r => r.Calcolo));
        return services;
    }

    /// <summary>Registra <typeparamref name="T"/> come <see cref="IGeneratoreDocumento"/> — <paramref name="riferimento"/> di default è <see cref="IGeneratoreDocumento.Id"/> dell'istanza risolta (lo stesso valore che <c>output[].riferimento</c> deve dichiarare), esplicito solo se deve differire.</summary>
    public static IServiceCollection AddGeneratoreDocumento<T>(this IServiceCollection services, string? riferimento = null) where T : class, IGeneratoreDocumento
    {
        services.TryAddSingleton<T>();
        services.AddSingleton(sp =>
        {
            var generatore = sp.GetRequiredService<T>();
            return new RegistrazioneGeneratoreDocumento(riferimento ?? generatore.Id, generatore);
        });
        services.TryAddSingleton<IReadOnlyDictionary<string, IGeneratoreDocumento>>(sp =>
            sp.GetServices<RegistrazioneGeneratoreDocumento>().ToDictionary(r => r.Riferimento, r => r.Generatore));
        return services;
    }
}
