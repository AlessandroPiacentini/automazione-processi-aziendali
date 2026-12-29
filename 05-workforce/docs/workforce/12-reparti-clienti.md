# 12 — Reparti di sviluppo

## 1. Obiettivo
Un gruppo di agenti con ruoli separati che porta un lavoro di sviluppo dalla richiesta alla proposta di merge. Controlli e merge li esegue il codice; la decisione resta al CEO.

**Stato:** realizzato per progetti interni e provato con git, build e test veri ma con agenti simulati. I reparti per clienti sono rifiutati dal codice (doc 08 §5).

## 2. Prerequisiti
- Un repository locale, indicato in `Workforce:Repositories`.
- I comandi di build, test, accettazione e copertura, decisi dal CEO: nessun agente li può cambiare.
- Un budget per il reparto.

Per un cliente servirebbero anche il suo consenso all'uso di strumenti AI sul codice e l'isolamento, che manca.

## 3. Ruoli
```mermaid
graph TB
  CEO((CEO)) --> PM[Project Manager]
  PM --> TL[Tech Lead]
  PM --> KK[Knowledge Keeper]
  PM --> TD[Test Designer]
  PM --> TR[Test Runner]
  TL --> DEV[Sviluppatori]
  TL --> SR[Reviewer Sicurezza]
```

| Ruolo | Compito | Non può |
|---|---|---|
| Project Manager | Apre i lavori, assegna, chiede il merge | Scrivere codice |
| Tech Lead | Piano tecnico e revisione finale | Approvare codice proprio |
| Knowledge Keeper | Mantiene `docs/context` nel repository | Modificare il codice |
| Sviluppatore | Scrive codice e test in un worktree dedicato | Fare push o merge, toccare i test di accettazione |
| Test Designer | Scrive i test di accettazione dalla specifica | Modificare il codice |
| Test Runner | Chiede le verifiche e analizza i fallimenti | Dichiarare un esito: lo misura il codice |
| Reviewer Sicurezza | Cerca segreti, vulnerabilità, dipendenze a rischio | Modificare il codice |

## 4. Avvio del reparto
1. `/reparto crea <id>`, oppure una proposta di HR approvata: nascono gli agenti, in prova.
2. `/reparto avvia <id>`: il Knowledge Keeper analizza il repository e il Test Runner registra la situazione di partenza dei test (*baseline*).
3. `/reparto operativo <id>`: solo ora il reparto accetta lavori.

## 5. Flusso di un lavoro
```mermaid
sequenceDiagram
  participant PM as Project Manager
  participant TL as Tech Lead
  participant D as Sviluppatore
  participant TD as Test Designer
  participant TR as Test Runner
  participant K as Codice
  participant CEO
  PM->>TL: lavoro con criteri di accettazione
  TL->>D: implementa in un worktree
  TL->>TD: criteri per i test
  D->>TR: pronto
  TR->>K: run_verification
  K-->>TR: build, test, accettazione, copertura
  Note over TL,K: Tech Lead e Reviewer Sicurezza registrano il verdetto
  PM->>K: prepare_merge
  K-->>PM: Definition of Done soddisfatta e riepilogo
  PM->>CEO: richiesta di approvazione
  CEO->>PM: approva
  PM->>K: request_merge
```

## 6. Definition of Done
La valuta il codice ([DefinitionOfDone.cs](../../src/GECO.Omni.Workforce.Orchestration/DefinitionOfDone.cs)), su prove raccolte da lui:
1. build riuscita sull'ultimo commit;
2. nessuna regressione rispetto alla baseline;
3. test di accettazione riusciti e approvati dal Test Designer;
4. copertura delle righe modificate sopra la soglia;
5. autore, Test Designer e revisori diversi (ORG-9);
6. revisione tecnica e di sicurezza approvate sull'ultimo commit;
7. nessun segreto nelle modifiche e nessuna dipendenza nuova non approvata;
8. `docs/context` aggiornato se cambia l'architettura.

Un controllo che non si può misurare vale come non superato. Un nuovo commit annulla verifiche e verdetti precedenti.

## 7. Decisioni che restano al CEO
- **Merge:** lo esegue il codice, solo con la Definition of Done soddisfatta e l'approvazione. Non fa push.
- **Push:** nei reparti nessun agente ha questo permesso.
- **Comunicazioni al cliente e rilasci:** nessuno strumento li prevede.

## 8. Riepiloghi
Ogni reparto ha un riepilogo giornaliero e un documento settimanale con avanzamento, qualità, rischi e consumi, ricavati dal registro.

## 9. Limiti
- Un solo repository per reparto.
- Nessun collegamento a Jira, Azure DevOps o GitHub: l'elenco dei lavori è interno.
- Non è stato misurato su una serie di lavori reali con agenti veri.
