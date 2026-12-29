# ADR-017 — Reparti di sviluppo: Definition of Done, verdetti e merge imposti dal codice

**Stato:** Accettato · **Data:** 17/11/2026 · **Precisa:** doc 12, ORG-4/5/7/8/9, ADR-013 §6, ADR-016

## Contesto
La Fase 4 chiede un reparto di sviluppo per un progetto (oggi solo progetti GECO: nessun cliente, per scelta del CEO) con ruoli separati e una Definition of Done «imposta dal PolicyEngine». Affidare la DoD alle istruzioni degli agenti violerebbe il principio per cui è il codice ad applicare le regole (ADR-005): un agente può dichiarare «test verdi» senza averli eseguiti.

## Decisione
**Reparto da template.** Il CEO scrive la richiesta (`<dati>/org/requests/<id>.json`: repository, comandi di build/test/accettazione/copertura, sviluppatori, budget) e `/reparto crea <id>` genera tenant e agenti (PM, Tech Lead, Knowledge Keeper, Test Designer, Test Runner, Reviewer Sicurezza, N Developer) tutti in prova, validati ORG-4/5 prima di scrivere. `/reparto avvia` mette in servizio gli agenti e affida l'onboarding al PM (KK → `docs/context`, Test Runner → baseline); finché il CEO non scrive `/reparto operativo` il reparto non accetta lavoro: il bus rifiuta task e deleghe a un reparto appena creato e `open_work_item` rifiuta un reparto non operativo. I comandi (build, test…) sono configurazione del CEO: nessun agente li scrive.

**ORG-4 e least privilege.** Per ORG-4 il manifest del PM e del Tech Lead contiene il tetto dei loro riporti, ma i loro *tool* no (il PM non ha file né shell). I ruoli sono poi imposti dal codice, non dal manifest: i verdetti li può dare solo l'agente designato nel reparto (`tech` Tech Lead, `security` Reviewer, `acceptance` Test Designer, `context` Knowledge Keeper), le verifiche le chiede solo il Test Runner, i work item e il merge sono del PM. Le scritture nelle cartelle di accettazione e in `docs/context` hanno capability dedicate (`fs.write_acceptance`, `fs.write_context`) valutate **prima** di `fs.write`: uno sviluppatore non può modificare i test del Test Designer.

**DoD valutata dal codice** (`DefinitionOfDone`) sull'evidenza raccolta dal control plane: build verde e test senza regressioni rispetto alla **baseline** (verifiche eseguite da `ProcessVerificationRunner` in un worktree temporaneo, esiti letti da TRX/JUnit), test di accettazione verdi e approvati dal Test Designer sul commit eseguito, copertura delle sole righe modificate (diff `-U0` + Cobertura) ≥ soglia, ORG-9 (autore, test designer e revisori distinti), review del Tech Lead e della sicurezza **sull'ultimo commit** (un commit nuovo rende tutto obsoleto), nessun segreto nel diff, nessuna dipendenza nuova senza approvazione del Tech Lead, `docs/context` aggiornato se cambia l'architettura. Un controllo non misurabile conta come non soddisfatto (fail closed).

**Merge.** `prepare_merge` controlla la DoD e prepara il riepilogo per il CEO (diff, verifiche, verdetti). `request_approval` per `request_merge` viene rifiutata se la DoD non è soddisfatta (al CEO non si chiede un merge che il codice rifiuterebbe). L'approvazione è legata agli argomenti (`work_item`), monouso, consumata dal servizio; il merge lo esegue il codice (`GitCli.MergeAsync`): in un worktree temporaneo con commit di merge (`--no-ff`), senza toccare le cartelle di lavoro di nessuno; il ramo base si aggiorna solo se nessun worktree lo ha in uso (altrimenti il risultato resta su `workforce/merge-<id>`). Nessun push: `git.push` resta del CEO.

**Reparti cliente: fail closed.** `CreateDepartmentAsync` rifiuta i reparti di tipo cliente finché non esiste l'esecuzione dei processi come utente dedicato (ADR-013 §6); in più `TenantRules` impedisce comunque la shell a un agente di un reparto cliente senza isolamento (difesa anche per dati scritti a mano). I reparti **interni** (progetti GECO) hanno la stessa fiducia del tenant personale.

**Report.** Ogni reparto, uscito dallo stato «creato», riceve il riepilogo giornaliero (con work item aperti/uniti/verificati) e la domenica il documento settimanale Markdown (avanzamento, velocity, qualità, rischi, consumi), tutto dall'audit con codice, zero token.

## Conseguenze e limiti dichiarati
- Un solo repository per reparto. Nessuna integrazione con Jira/Azure DevOps/GitHub Issues (richiede credenziali): il backlog è l'insieme dei work item aperti dal PM; l'astrazione di un tracker esterno è da fare con il primo cliente.
- `run_verification` è sincrono: una suite molto lunga può superare il timeout dei tool MCP di Claude Code (configurabile).
- I test di accettazione del Test Designer stanno su un proprio ramo e vengono uniti al ramo dello sviluppatore per la verifica e al merge; `docs/context` del Knowledge Keeper vive su un ramo del repository finché il CEO non decide dove tenerlo.
- La pipeline è provata con git e verifiche vere e rami scriptati; i task con agenti LLM veri e una misura su almeno 10 lavori reali si faranno sul primo progetto vero.
