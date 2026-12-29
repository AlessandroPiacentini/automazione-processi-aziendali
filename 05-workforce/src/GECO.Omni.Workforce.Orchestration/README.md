# Workforce.Orchestration

Il cuore operativo: porta un messaggio dalla persona all'agente e il risultato indietro.

- [Gateway/](Gateway): instradamento ([MessageRouter.cs](Gateway/MessageRouter.cs)), pulsanti e comandi.
- [AgentTaskRunner.cs](AgentTaskRunner.cs): un turno alla volta per agente, budget, pausa, nuovi tentativi.
- [BusToolService.cs](BusToolService.cs): esegue gli strumenti `geco-bus`.
- [Quarantine.cs](Quarantine.cs): lettura sicura dei testi esterni.
- [OutboundService.cs](OutboundService.cs): controlli su messaggi, post e appuntamenti in uscita. Contiene anche `LeadCollector`, oggi usato solo nei test.
- [DevelopmentService.cs](DevelopmentService.cs), [DefinitionOfDone.cs](DefinitionOfDone.cs), [VerificationRunner.cs](VerificationRunner.cs): lavori di sviluppo verificati dal codice.
- [HiringDrafts.cs](HiringDrafts.cs): bozze di assunzione.
- [ImprovementPipeline.cs](ImprovementPipeline.cs): proposta, valutazione, approvazione, monitoraggio, annullamento.
- [DigestBuilder.cs](DigestBuilder.cs), [BudgetAdvisor.cs](BudgetAdvisor.cs): riepiloghi e suggerimenti sui tetti.
