# GECO.CRM.Domain

Le regole del CRM, senza dipendenze da pacchetti esterni.

- [Entities](Entities): gli oggetti principali. [Contact](Entities/Contact.cs) è il centro: ogni cambio di stato passa da un suo metodo; invii, risposte e chiamate vengono anche scritti nella cronologia. Altri: [SendJob](Entities/SendJob.cs) (un'email in coda), [SequenceEnrollment](Entities/SequenceEnrollment.cs) (un contatto dentro una sequenza), [AgentDecision](Entities/AgentDecision.cs), [Escalation](Entities/Escalation.cs) (una segnalazione che richiede una persona).
- [Enums](Enums): gli stati possibili.
- [Repositories](Repositories): le interfacce di accesso ai dati, realizzate in Infrastructure.
- [Validation](Validation): frasi vietate, controllo del playbook, calcolo dell'hash delle decisioni.
- [EmailPatterns](EmailPatterns): le sei forme di indirizzo riconosciute (per esempio `nome.cognome`).
- [Calibration](Calibration): misura di quanto le previsioni dell'agente corrispondono ai risultati.
- [Normalization](Normalization): nomi di azienda confrontabili tra loro, elenco dei domini email generici.
- [Experiments](Experiments): assegnazione stabile a una variante A/B. Provata dai test, non ancora usata dagli invii.
- [Verification](Verification): interfaccia della verifica email.
