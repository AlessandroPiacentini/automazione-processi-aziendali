# ADR-016 — Organizzazione viva: assunzioni approvate dal CEO, stati, report generati dal codice

**Stato:** Accettato · **Data:** 17/11/2026 · **Precisa:** ORG-4…ORG-8, ADR-005 (policy), ADR-009 (hook)

**Aggiornamento:** in seguito `dir.generale` è diventato attivo e riceve per primo i messaggi del CEO (doc 07 §4). `mgr.operations` resta in bozza.

## Contesto
Fino alla Fase 2 l'organizzazione era solo l'insieme dei manifest in git, letti all'avvio. La Fase 3 chiede che il CEO possa far assumere un agente a voce, vederlo in prova, attivarlo, e ricevere ogni giorno un riepilogo. Il rischio è che un agente (anche HR) si dia da solo potere o personale: contro il principio per cui è il codice ad applicare le regole (ADR-005).

## Decisione
**Organizzazione viva.** I manifest in git restano la base. Gli agenti assunti e i cambi di stato stanno in `<dati>/org/` (`agents/<tenant>/<id>.agent.yaml`, `states.json`) e si sovrappongono alla base all'avvio e a ogni modifica. Il `ManifestRegistry` è sostituibile in modo atomico (istantanea immutabile): tutti i componenti tengono la stessa istanza e vedono subito il cambiamento. Dati non più coerenti con l'organizzazione fermano l'avvio con un messaggio (fail closed).

**Chi può cambiare l'organizzazione (ORG-7).** Solo il CEO: `AgentLifecycle` accetta come attori il CEO (comandi `/attiva`, `/sospendi`, `/licenzia … conferma` dal suo canale) e il CEO che ha approvato una proposta. Ogni altro attore (agente, sistema) è rifiutato e il tentativo va nell'audit (`org.denied`). Un agente assunto nasce **sempre in prova**; non esiste un percorso agente→attivo.

**Assunzione.** `staff.hr` ha `org.read` e `org.propose`; `org.hire` è **critica**, quindi mai fra i consentiti e sempre con approvazione. Il flusso: `get_org_info` → `preview_hire` (il codice valida il manifest contro tutta l'organizzazione: schema, ORG-4 permessi dentro quelli del responsabile, ORG-5 budget dei riporti dentro quello del responsabile, tenant, id, capability note, nessun jolly o critica fra i consentiti) → bozza con id = hash del contenuto + **lettera d'assunzione** → `request_approval` per `propose_hire {bozza}` → approvazione del CEO → `propose_hire`. L'approvazione è legata ad agente, tool e hash degli argomenti, è monouso e **la consuma il servizio**, non l'hook: una bozza diversa non è coperta. Le bozze sono per tenant (ORG-8) e scadono dopo 7 giorni.

**Prova supervisionata.** Un agente in prova non esegue nulla di rischio medio o superiore senza approvazione, anche se il manifest lo consentirebbe (le azioni di base restano libere). È il «dry run» pratico: il CEO vede e approva ogni effetto esterno finché non attiva l'agente.

**Report.** Riepilogo giornaliero (20:00) e settimanale (domenica 18:00) costruiti **dall'audit con codice**: zero token, nessun agente. Id deterministici (`report_daily_…`), quindi un riavvio non li duplica; se il PC era spento, il riepilogo parte all'accensione entro 6 ore. `staff.reporting` è un ruolo di **codice**, non un agente: così il report non può raccontare ciò che non è nell'audit.

## Alternative scartate
- HR che scrive direttamente i file dei manifest: aggira ORG-4/5 e l'approvazione.
- Un agente `staff.reporting` basato su LLM: costa token ogni giorno e può inventare.

## Conseguenze
- `ManifestRegistry.Replace`, `AgentLifecycle`, `HiringDrafts`, `DigestBuilder`, `ReportScheduler`, tool `get_org_info`/`preview_hire`/`propose_hire` (gli schemi sono nella definizione condivisa di `geco-bus`).
- `ops.calendario` e `ops.dev` sono marcati `attivo` nei manifest (erano di fatto in servizio); `dir.generale` e `mgr.operations` restano `bozza` (non eseguono task).
- I template di reparto completi (`dipartimento-sviluppo`) arrivano con la Fase 4, che li usa.
