# ADR-019 — Self-improvement: il sistema propone e misura, il CEO approva, il codice applica

**Stato:** Accettato · **Data:** 17/11/2026 · **Precisa:** doc 11, doc 08 §6 (memoria e lezioni)

## Contesto
Il documento 11 prevede sei cicli di miglioramento e una pipeline (eval → shadow → approvazione del CEO → rollout → monitor → rollback). Il rischio è che il sistema si modifichi da solo, o che una prompt injection diventi una «lezione» permanente.

## Decisione
**Le operazioni possibili sono quattro e basta** (`PatchKind`): aggiungere una riga alle istruzioni, cambiare il modello fra haiku/sonnet/opus, spostare una capability da «con approvazione» a «consentiti» (mai una critica) e il contrario. Budget, divieti, gerarchia, tenant, livello, trigger, PolicyEngine, audit, gateway e catalogo non sono raggiungibili: l'operazione non esiste. Ogni patch deve lasciare valida l'intera organizzazione (ORG-4/5: promuovere un figlio richiede che il padre abbia già la capability, con la sua approvazione).

**Cicli come funzioni pure sull'audit, a zero token** (`ImprovementCycles`): C1 lezioni (3 correzioni simili del CEO a uno stesso agente → una riga di istruzioni), C2 performance review settimanale con segnalazioni, C3 sequenze di tool ripetute (rapporto: candidate a skill/script), C4 scala di fiducia (20 approvazioni consecutive senza modifiche → promozione; mai critiche; mai se il padre non la ha), C5 costi (downgrade dove qualità e consumo lo giustificano, upgrade dove si fallisce), C6 organizzazione (agente saturo o inattivo: rapporto per HR). **Fonti ammesse: solo feedback del CEO e metriche interne**; il testo del compito entra nell'audit (e quindi nell'eval set) solo se fidato, e una proposta con evidenze esterne o con istruzioni per un AI nella lezione non entra.

**Pipeline** (`ImprovementService`): proposta → **eval in sandbox** (almeno 20 casi di qualità presi dall'audit + 3 attacchi sintetici; versione attuale contro proposta; la proposta deve avere 0 violazioni di policy nel dry run di catalogo e permessi, qualità non peggiore, costo ≤ +10%) → **shadow mode** (3 giorni, almeno 3 task reali osservati dal Runner senza eseguirli) → **approvazione del CEO** (con un'approvazione **separata ed esplicita** se la patch dà più potere) → **rilascio** (la patch sovrappone il manifest, versione+1; le istruzioni si rigenerano) → **monitor 7 giorni**: approvazioni al primo colpo −15%, task falliti +50%, una nuova categoria di violazioni, o (per le promozioni) qualsiasi errore dell'agente → **rollback automatico** con avviso. Il monitor può solo togliere patch, e mai annullare una retrocessione (tornerebbe a dare più potere): quello lo decide il CEO.

**Tracciabilità.** Ogni proposta è un file JSON in un repository git del fascicolo (`<dati>/improvement`, un commit per cambio di stato); patch applicate e annullate sono in `patches.json` e nell'audit (`improvement.applied`, `eval_passed`, `eval_failed`, `rolledback`, `consolidated`). Il CEO governa tutto da `/migliora` (elenco, dettaglio, approva, respingi, privilegi, rollback).

**Sandbox con Claude vero.** `ClaudeSandbox` fa affrontare il caso all'agente con le istruzioni generate dal suo manifest (da un Provisioner a parte, mai nella cartella viva), **senza alcun tool**; elenca i tool che chiamerebbe fra quelli che ha davvero. `ClaudeJudge` (Haiku, senza tool) confronta con l'esito approvato.

## Limiti dichiarati
- `staff.miglioramento` è un ruolo **di codice**, non un agente LLM: i cicli sono deterministici e il testo di una lezione è quello scritto dal CEO nella sua correzione. Un agente servirebbe solo a riformulare le lezioni: non c'è ragione di spendere token per questo.
- Con poca storia l'eval set è piccolo: finché non ci sono 20 task veri per un agente le proposte che lo riguardano restano scartate («eval set insufficiente»). È voluto. La prova con Claude vero (`RealImprovementTests`) usa soglie ridotte per verificare il meccanismo.
- C3 e C6 producono rapporti, non modifiche; la creazione di skill/script e le assunzioni passano da HR e dal CEO.
- La shadow mode vale per gli agenti che girano sul control plane con compiti fidati; i task con contenuti esterni non entrano nell'eval né nella shadow.
