# GECO.CRM.Infrastructure

Accesso ai dati e servizi usati sia dal portale sia dal worker.

| Cartella | Contenuto |
|---|---|
| [Persistence](Persistence) | Contesto Entity Framework Core su SQLite, configurazione delle tabelle, migrazioni |
| [Repositories](Repositories) | Letture e scritture; [SendJobQueue](Repositories/SendJobQueue.cs) (coda), [AgentDecisionRepository](Repositories/AgentDecisionRepository.cs) (registro AI), statistiche |
| [Guardrails](Guardrails) | [GuardrailEvaluator](Guardrails/GuardrailEvaluator.cs) decide se un'email può partire; [GuardrailService](Guardrails/GuardrailService.cs) è l'interruttore di arresto |
| [Anomalies](Anomalies) | [AnomalyDetector](Anomalies/AnomalyDetector.cs): sei controlli, quattro fermano gli invii |
| [Sequences](Sequences) | [SequenceEngineService](Sequences/SequenceEngineService.cs): avanza, rimanda o interrompe |
| [Mailing](Mailing) | Compilazione dei template e classificazione delle risposte a parole chiave |
| [EmailPatterns](EmailPatterns) | Impara la forma degli indirizzi di un dominio e, solo se nota, ne deduce uno |
| [Verification](Verification) | Sintassi e record MX, servizio esterno facoltativo, risultati in cache |
| [Sourcing](Sourcing) | Candidati e schede di ricerca sulle aziende |
| [Predictions](Predictions) | Confronta le previsioni dell'agente con quanto è successo |
| [Health](Health) | Battito dei processi e chiusura delle esecuzioni bloccate |
| [Seeding](Seeding) | Dati iniziali, importazione, unione dei doppioni |
| [Experiments](Experiments) | Versioni dei template per le prove A/B, non ancora collegate agli invii |

Un record MX dice quale server riceve la posta di un dominio: se manca, l'indirizzo non può funzionare.
