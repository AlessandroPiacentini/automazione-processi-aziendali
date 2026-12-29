using GECO.Omni.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Omni.Cqs.Tools;

/// <summary>Extension methods per registrare i tool agente del dominio CQS.</summary>
public static class CqsToolsServiceExtensions
{
    /// <summary>
    /// Registra tutti e sei i tool agente del dominio CQS previsti dal piano (FASE 6.1 + 7.1):
    /// <c>screening_aml</c>, <c>estrai_documento</c>, <c>verifica_completezza</c>,
    /// <c>calcola_quota_cedibile</c>, <c>valuta_coerenza</c>, <c>genera_fascicolo</c>. Scoped: ogni
    /// tool inietta <see cref="IAgenticContextProvider"/>, anch'esso Scoped (stesso pattern di Judge.Tools).
    /// </summary>
    public static IServiceCollection AddCqsTools(this IServiceCollection services)
    {
        services.AddScoped<IAgentTool, ScreeningAmlTool>();
        services.AddScoped<IAgentTool, EstraiDocumentoTool>();
        services.AddScoped<IAgentTool, VerificaCompletezzaTool>();
        services.AddScoped<IAgentTool, CalcolaQuotaCedibileTool>();
        services.AddScoped<IAgentTool, ValutaCoerenzaTool>();
        services.AddScoped<IAgentTool, GeneraFascicoloTool>();
        return services;
    }
}
