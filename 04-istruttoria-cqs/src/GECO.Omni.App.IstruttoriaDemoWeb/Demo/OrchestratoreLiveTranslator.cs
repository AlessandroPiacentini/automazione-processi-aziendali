using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Esito;
using GECO.Omni.Istruttoria.Core.Orchestrazione;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>
/// F2.11 (`07-roadmap-work-package.md`): traduce lo stream di <see cref="EventoIstruttoria"/> di
/// <see cref="OrchestratoreIstruttoria"/> (F2.5) in eventi SSE — equivalente, per il motore
/// deterministico, di <c>LiveTranslatorGenerico</c> (flusso ad agente). Molto più semplice del
/// traduttore ad agente: non c'è nulla da dedurre da un JSON di tool call o da accumulare fra eventi
/// sparsi — l'orchestratore dichiara già <see cref="NodoAvviato"/>/<see cref="NodoConcluso"/> per
/// capacità e l'esito finale è già un <see cref="EsitoIstruttoria"/> completo
/// (<see cref="IstruttoriaConclusa"/>), non va ricostruito da eventi grezzi.
///
/// <b>Scoperto per costruzione (D12, F2.5)</b>: l'orchestratore non rilegge mai un documento, quindi
/// non esiste qui il caso "seconda lettura sovrascrive la prima" che il traduttore ad agente doveva
/// gestire con stato e numeri di turno.
///
/// <b>Non ancora emessi</b>: <c>doc</c>/<c>checklist</c>/<c>calcolo</c>/<c>audit</c>/
/// <c>requisiti_assicurativi</c> — quei pannelli della UI ricca restano popolati solo dal flusso ad
/// agente per ora (dichiarato, non un difetto: fuori dal criterio di accettazione di F2.11, che
/// riguarda solo la coerenza di <c>stage</c>/<c>outcome</c>).
/// </summary>
internal sealed class OrchestratoreLiveTranslator(DefinizioneFascicolo definizione)
{
    private readonly IReadOnlyDictionary<string, string> _nodoPerCapacita =
        definizione.Pipeline.ToDictionary(p => p.Capacita, p => p.Id);

    public IEnumerable<(string Type, string Data)> Traduci(EventoIstruttoria evt)
    {
        switch (evt)
        {
            case NodoAvviato n:
                if (_nodoPerCapacita.TryGetValue(n.Capacita, out var idAvviato))
                    yield return ("stage", SseJson.Write(new StageEvent(idAvviato, "work", null)));
                break;

            case NodoConcluso n:
                if (_nodoPerCapacita.TryGetValue(n.Capacita, out var idConcluso))
                    yield return ("stage", SseJson.Write(new StageEvent(idConcluso, n.Stato, n.Dettaglio)));
                break;

            case ErroreTecnico e:
                // Nessun NodoConcluso segue un ErroreTecnico per la stessa capacità (l'orchestratore si
                // ferma lì per quel nodo) — senza questo, la UI vedrebbe uno spinner eterno invece di un
                // blocco esplicito. Stesso principio della rete di sicurezza P1 del flusso ad agente
                // (CapacitaAttiveNonTerminali), qui garantito dalla forma stessa degli eventi.
                if (_nodoPerCapacita.TryGetValue(e.Capacita, out var idErrore))
                    yield return ("stage", SseJson.Write(new StageEvent(idErrore, "block", $"Errore tecnico: {e.Causa}")));
                break;

            case IstruttoriaConclusa c:
                yield return ("outcome", SseJson.Write(TraduciEsito(c.Esito)));
                break;
        }
    }

    private static OutcomeEvent TraduciEsito(EsitoIstruttoria esito) => new(
        Cls: esito.Cls switch
        {
            ClasseEsito.Verde => "green",
            ClasseEsito.Ambra => "amber",
            _ => "red",
        },
        Title: esito.Title,
        Reason: esito.Reason,
        Evidence: AEvidenceUi(esito.Evidence),
        Segnalazioni: AEvidenceUi(esito.Segnalazioni),
        Informazioni: AEvidenceUi(esito.Informazioni));

    private static IReadOnlyList<EvidenceUi> AEvidenceUi(IEnumerable<EvidenzaEsito> lista) =>
        lista.Select(e => new EvidenceUi(e.Chiave, e.Valore)).ToList();
}
