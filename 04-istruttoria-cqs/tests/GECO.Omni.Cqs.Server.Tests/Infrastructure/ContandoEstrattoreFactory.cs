using GECO.Omni.Cqs.Server.Istruttorie;
using GECO.Omni.Istruttoria;

namespace GECO.Omni.Cqs.Server.Tests.Infrastructure;

/// <summary>Conta le chiamate a <see cref="Crea"/> — usato per dimostrare che un ricalcolo (F3.3, ADR-05) non ne fa nemmeno una: il worker non passa mai da <see cref="IEstrattoreFactory"/> in quel ramo.</summary>
public sealed class ContandoEstrattoreFactory(IEstrattoreFactory interno) : IEstrattoreFactory
{
    public int Chiamate { get; private set; }

    public IDefinizioneDocumentExtractor Crea(DefinizioneFascicolo definizione, PolicyClienteRisolta? policyCliente)
    {
        Chiamate++;
        return interno.Crea(definizione, policyCliente);
    }
}
