using GECO.Omni.Istruttoria;

namespace GECO.Omni.Cqs.Server.Istruttorie;

/// <summary>
/// Costruisce l'estrattore legato a una specifica definizione/policy per un'esecuzione — stesso motivo
/// del binding "per-run" della demo (<c>DemoRuntime.BuildServices</c>): <c>SchemaGuidedDefinizioneExtractor</c>
/// cattura <c>DefinizioneFascicolo</c> nel proprio stato, quindi non può essere un singleton condiviso
/// fra esecuzioni con definizioni diverse. Il worker (<see cref="IstruttoriaWorker"/>) ne chiede uno
/// nuovo a ogni job. I test sostituiscono questa interfaccia con un estrattore da ground truth (stessa
/// tecnica di <c>OrchestratoreIstruttoriaParitaTests</c>, Cqs) — zero chiamate al modello.
/// </summary>
public interface IEstrattoreFactory
{
    IDefinizioneDocumentExtractor Crea(DefinizioneFascicolo definizione, PolicyClienteRisolta? policyCliente);
}
