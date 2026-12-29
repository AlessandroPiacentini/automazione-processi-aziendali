using GECO.Omni.Abstractions;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Motori;
using GECO.Omni.Memory;
using GECO.Omni.Memory.Documents.Parsers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Cqs.Server.Istruttorie;

/// <summary>Costruisce il <see cref="SchemaGuidedDefinizioneExtractor"/> reale (LLM) — stessa chiamata di <c>DemoRuntime.BuildServices</c> (App.IstruttoriaDemoWeb), qui dietro <see cref="IEstrattoreFactory"/> perché l'host, a differenza della demo, non ricostruisce l'intero contenitore DI per ogni esecuzione.</summary>
public sealed class SchemaGuidataEstrattoreFactory(
    IServiceProvider provider,
    IOptions<ServerOptions> opzioni) : IEstrattoreFactory
{
    public const string ChiaveProviderLlm = "llm";

    public IDefinizioneDocumentExtractor Crea(DefinizioneFascicolo definizione, PolicyClienteRisolta? policyCliente) =>
        new SchemaGuidedDefinizioneExtractor(
            definizione,
            provider.GetRequiredService<IDocumentParser>(),
            provider.GetRequiredKeyedService<IAiResponsesClient>(ChiaveProviderLlm),
            opzioni.Value.Llm.Model,
            provider.GetRequiredService<IRiquadroLocator>(),
            provider.GetService<ILogger<SchemaGuidedDefinizioneExtractor>>(),
            supportaOutputStrutturato: true,
            policyCliente: policyCliente);
}
