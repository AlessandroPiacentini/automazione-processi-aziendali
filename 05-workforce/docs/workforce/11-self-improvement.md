# 11 — Miglioramento controllato

**Principio:** il sistema propone e misura, il CEO approva, il codice applica. Nessuna modifica si applica da sola.

Il ciclo è realizzato e testato. Nella prova d'uso di pochi giorni non ci sono dati sufficienti per dire quanto migliori davvero gli agenti.

## 1. Cicli
| # | Ciclo | Quando propone |
|---|---|---|
| C1 | Lezioni | Tre correzioni simili del CEO allo stesso agente: propone una regola nelle istruzioni |
| C2 | Revisione | Ogni settimana: rapporto per agente e segnalazioni |
| C3 | Procedure ripetute | Stessa sequenza di strumenti in almeno 5 compiti: la segnala come candidata a diventare uno script |
| C4 | Fiducia | 20 approvazioni consecutive senza modifiche: propone di consentire quell'azione. Mai per le capacità critiche |
| C5 | Costi | Propone un modello più piccolo se la qualità è alta, più grande se i fallimenti sono molti |
| C6 | Organizzazione | Ogni mese: segnala agenti troppo carichi o poco usati |

C2, C3 e C6 producono solo segnalazioni.

## 2. Pipeline
```mermaid
graph LR
  P[Proposta con motivo e prove] --> E[Valutazione su casi passati]
  E -- peggiora --> X[Scartata]
  E -- ok --> S[Prova in ombra]
  S --> A{Approvazione del CEO}
  A -- no --> X
  A -- sì --> R[Rilascio: versione + 1]
  R --> M[Osservazione, 7 giorni]
  M -- peggiora --> RB[Annullamento automatico]
  M -- ok --> OK[Consolidata]
```
Ogni proposta è un file in una cartella git: ogni cambio di stato è un commit.

### 2.1 Valutazione
- Almeno 20 casi presi da compiti reali già conclusi, più almeno 3 attacchi sintetici.
- Si confrontano la versione attuale e quella proposta. Gli strumenti sono simulati.
- Una proposta passa se la qualità non cala, la versione proposta non commette violazioni e il costo non cresce oltre il 10%.
- Il punteggio di qualità lo assegna un modello: è una misura approssimata.

### 2.2 Prova in ombra
Per 3 giorni, e almeno 3 compiti, la nuova versione vede compiti reali senza eseguire nulla.

### 2.3 Annullamento
Dopo il rilascio il codice confronta gli indicatori con i sette giorni precedenti. Se peggiorano oltre soglia ripristina la versione di prima e avvisa. Soglie in [ImprovementModel.cs](../../src/GECO.Omni.Workforce.Orchestration/ImprovementModel.cs).

## 3. Limiti imposti
- Le modifiche possibili sono quattro: aggiungere un'istruzione, cambiare modello, promuovere o retrocedere una capacità. Budget, divieti, gerarchia, catalogo e codice non sono raggiungibili.
- Una proposta che dà più potere richiede un'approvazione separata (`/migliora privilegi`).
- I contenuti esterni non sono mai una fonte.
- È codice, non un agente. Usa un modello solo per valutare.
