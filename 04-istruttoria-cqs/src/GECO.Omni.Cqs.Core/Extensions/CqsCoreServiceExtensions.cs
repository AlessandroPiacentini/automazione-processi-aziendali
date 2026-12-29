using GECO.Omni.Cqs;
using GECO.Omni.Judge;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.Omni.Cqs.Core;

/// <summary>Extension methods per registrare il dominio CQS deterministico nel container DI.</summary>
public static class CqsCoreServiceExtensions
{
    /// <summary>
    /// Registra lo store pratiche in-memory, il calcolo quota cedibile, il controllo di completezza
    /// per platea, lo screening AML/PEP (stub), il placeholder di verifica SIC e il gate di coerenza
    /// documentale, con le opzioni di default (valori <b>DA VALIDARE</b> per
    /// <see cref="QuotaCedibileOptions"/> e <see cref="AmlScreeningOptions"/>, vedi le rispettive
    /// classi). <see cref="ICoerenzaDocumentaleGate"/> richiede che l'host abbia cablato il
    /// subsistema Judge (<c>AddOmniJudgeCore()</c> + <c>AddFileSystemRubrics()</c>), altrimenti la
    /// risoluzione di <see cref="IJudgeService"/> fallisce solo quando il gate viene effettivamente
    /// usato. <see cref="IDocumentExtractor"/> (<see cref="SchemaGuidedDocumentExtractor"/>) <b>non</b>
    /// è registrato qui: richiede un <c>IAiResponsesClient</c> keyed sul provider scelto dall'host —
    /// wiring esplicito in <c>Program.cs</c> (FASE 6). Registra anche <see cref="IFascicoloBuilder"/>
    /// (FASE 7): assembla il fascicolo dai documenti/campi già estratti, non include ancora l'esito
    /// delle verifiche (vedi i commenti XML sulla classe). Registra anche <see cref="GalleriaCasiLoader"/>:
    /// dal task <c>cqs-task-consolidamento-dataset.md</c> carica i 25 fascicoli del corpus realistico
    /// da <c>data/cqs-demo/corpus/realistico/cqs-corpus/manifest.json</c> (dataset canonico unico —
    /// la vecchia galleria testuale a 8 casi, <c>data/cqs-demo/casi/</c>, è stata ritirata).
    /// </summary>
    public static IServiceCollection AddCqsCore(this IServiceCollection services)
    {
        services.AddSingleton<IPraticaStore, InMemoryPraticaStore>();
        services.AddSingleton<IQuotaCedibileCalculator, QuotaCedibileCalculator>();
        services.AddSingleton<ICompletenessChecker, CompletenessChecker>();
        services.AddSingleton<IAmlScreeningService, PepListAmlScreeningService>();
        services.AddSingleton<ISicLookup, StubSicLookup>();
        services.AddSingleton<ICoerenzaDocumentaleGate, CoerenzaDocumentaleGate>();
        services.AddSingleton<IFascicoloBuilder, FascicoloBuilder>();
        // FASE 5.3: richiede che l'host registri IAuditLog (es. new HashChainedAuditLog(new AuditOptions{...})) —
        // scelta della connection string è una decisione host-level, non presa qui.
        // FASE 10: registrata anche come ICqsAuditTrail (Cqs.Abstractions) — è così che i tool
        // (ports-only) la iniettano per registrare le proprie esecuzioni.
        services.AddSingleton<CqsAuditTrail>();
        services.AddSingleton<ICqsAuditTrail>(sp => sp.GetRequiredService<CqsAuditTrail>());
        // FASE 9: carica i fascicoli sintetici della galleria da data/cqs-demo/casi/manifest.json.
        services.AddSingleton<GalleriaCasiLoader>();
        return services;
    }
}
