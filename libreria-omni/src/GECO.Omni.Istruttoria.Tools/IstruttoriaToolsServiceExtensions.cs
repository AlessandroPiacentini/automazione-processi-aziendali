using GECO.Omni.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Omni.Istruttoria.Tools;

/// <summary>Extension methods per registrare i tool agente del motore di istruttoria generico.</summary>
public static class IstruttoriaToolsServiceExtensions
{
    /// <summary>
    /// Registra i cinque tool generici della spec Fase 4 (<c>estrai_documento</c>,
    /// <c>verifica_completezza</c>, <c>valuta_confronti</c>, <c>esegui_calcolo</c>,
    /// <c>genera_fascicolo</c>) più i due tool P3
    /// <c>screening_aml</c>/<c>valuta_coerenza</c>. Scoped: ogni tool inietta
    /// <see cref="IAgenticContextProvider"/>, anch'esso Scoped — stesso pattern di
    /// <c>AddCqsTools()</c>. Le dipendenze opzionali (<see cref="IDefinizioneContextProvider"/>,
    /// <see cref="IPraticaGenericaStore"/>, <see cref="IDefinizioneDocumentExtractor"/>, i
    /// calcolatori, <see cref="IAmlScreeningGenerico"/>, <c>IJudgeService</c>) restano a carico
    /// dell'host: senza di esse ogni tool si disabilita da solo (<c>IsEnabled()</c>), non lancia.
    /// La registrazione qui è **sempre** incondizionata (come <c>AddCqsTools()</c>) — è la
    /// composition root dell'host, non questo metodo, a decidere se aggiungere
    /// <c>screening_aml</c>/<c>valuta_coerenza</c> al profilo agente in base a
    /// <c>aml.attivo</c>/<c>giudice.attivo</c> della definizione attiva.
    /// </summary>
    public static IServiceCollection AddIstruttoriaTools(this IServiceCollection services)
    {
        services.AddScoped<IAgentTool, EstraiDocumentoTool>();
        services.AddScoped<IAgentTool, VerificaCompletezzaTool>();
        services.AddScoped<IAgentTool, ValutaConfrontiTool>();
        services.AddScoped<IAgentTool, EseguiCalcoloTool>();
        services.AddScoped<IAgentTool, GeneraFascicoloTool>();
        services.AddScoped<IAgentTool, ScreeningAmlTool>();
        services.AddScoped<IAgentTool, ValutaCoerenzaTool>();
        return services;
    }
}
