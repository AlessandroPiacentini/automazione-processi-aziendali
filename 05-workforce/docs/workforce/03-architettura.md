# 03 — Architettura

## 1. Vista d'insieme

```mermaid
graph TB
  CEO((CEO)) <--> TG[Bot Telegram]
  subgraph CP[Control plane, un solo processo]
    GW[Gateway e Router]
    BUS[(Bus su SQLite)]
    RUN[Runner]
    SCH[Scheduler]
    POL[PolicyEngine]
    PRV[Provisioner]
    REG[(Organigramma)]
    AUD[(Registro)]
    REP[Riepiloghi]
  end
  subgraph LOC[Nodo locale]
    CC1[Sessioni Claude Code]
  end
  subgraph REM[Nodo remoto, facoltativo]
    NH[NodeHost] --> CC2[Sessioni Claude Code]
  end
  TG <--> GW
  GW <--> BUS
  BUS <--> RUN
  RUN --> SCH
  RUN --> PRV
  PRV --> REG
  RUN --> CC1
  NH -->|chiede comandi via HTTP| CP
  CC1 -->|hook e geco-bus| POL
  CC2 -->|hook e geco-bus| POL
  POL --> AUD
  BUS --> AUD
  AUD --> REP
```

Principi:
- **Un solo punto di decisione.** Stato, permessi e registro stanno nel control plane. I nodi eseguono e basta.
- **Architettura a porte e adattatori.** Il nucleo dipende da interfacce; Telegram, Claude Code e SQLite si possono sostituire.
- **Le regole le applica il codice**, sia quando un messaggio entra nel bus sia quando un agente usa uno strumento.

Il disegno iniziale metteva il control plane su un server sempre acceso ([ADR-004](adr/ADR-004-control-plane-su-vps.md)). Oggi gira sul PC, in un solo processo ([ADR-010](adr/ADR-010-host-unico-fase-1-e-api-del-bus.md)): quando il PC è spento il sistema è fermo.

## 2. Componenti

| Componente | Responsabilità | Progetto |
|---|---|---|
| Gateway | Riceve testo, vocali e pulsanti da Telegram; invia notifiche. Accetta solo l'ID del CEO | `Gateway.Telegram`, `Orchestration` |
| Router | Sceglie il destinatario di un messaggio nuovo (doc 07 §4) | `Orchestration` |
| Bus | Coda persistente, nuovi tentativi, messaggi non consegnabili, scadenze | `Storage.Sqlite` |
| Organigramma | Manifest, gerarchia, stati degli agenti, reparti | `Registry` |
| Scheduler | Sceglie il nodo, gestisce attese e cadute (doc 06) | `Scheduling` |
| PolicyEngine | Permessi, approvazioni, budget. In dubbio, nega | `Policy` |
| Registro | Eventi concatenati con hash, uno per tenant (doc 09) | `Audit.Sqlite` |
| Provisioner | Dal manifest alla cartella e alla configurazione dell'agente | `Provisioning` |
| Runner | Avvia e riprende le sessioni, conta i token, applica pausa e budget | `Orchestration`, `Runtime.ClaudeCode` |
| Agente di nodo | Registrazione, segnale di vita, esecuzione dei comandi | `NodeAgent`, `NodeHost` |
| `geco-bus` | Strumenti con cui l'agente parla al sistema (doc 07 §3) | `Mcp.Bus` |
| Riepiloghi | Giornaliero e settimanale, dal registro | `Orchestration` |

Non realizzati: memoria a lungo termine degli agenti, interfacce diverse da Telegram, bus su un broker esterno.

## 3. Flussi principali

### 3.1 Richiesta del CEO
```mermaid
sequenceDiagram
  participant C as CEO (Telegram)
  participant G as Gateway
  participant B as Bus
  participant D as Direttore
  participant A as ops.calendario
  participant P as PolicyEngine
  C->>G: Sposta la riunione di domani alle 15
  G->>B: compito per dir.generale
  B->>D: avvia il turno
  D->>B: hand_over a ops.calendario
  B->>A: avvia il turno
  A->>P: prova a modificare l'evento
  P-->>A: negato, serve approvazione
  A->>B: request_approval con gli argomenti esatti
  B->>C: richiesta con pulsanti
  C->>B: approva
  B->>A: riprende la sessione
  A->>P: stessa chiamata
  P-->>A: consentita, approvazione consumata
  A->>B: complete_task con esito e motivazione
  B->>C: esito
```

### 3.2 Evento esterno
1. Codice, non un modello, riceve l'evento. Oggi esiste il webhook WhatsApp; il rilevatore di nuovi lead (`LeadCollector`) è scritto e testato ma non avviato.
2. Il testo passa dalla quarantena (doc 08 §2) e diventa un insieme chiuso di campi.
3. L'agente riceve solo quei campi, marcati come dato esterno.
4. L'agente propone una risposta. Dopo l'approvazione la invia il codice, non l'agente.

Il percorso è provato dai test. Nell'uso reale CRM, social e WhatsApp sono disattivati.

### 3.3 Domanda asincrona
`ask_user` ritorna subito; l'agente può chiudere il turno. Quando arriva la risposta, o quando la domanda scade, il bus riattiva l'agente nella stessa conversazione.

## 4. Modello di esecuzione degli agenti
Una sessione per compito (`runtime.modo: task`). Il Runner avvia Claude Code, riprende la sessione se la conversazione continua e la chiude alla fine.
La modalità `resident`, una sessione sempre aperta, è stata valutata e scartata ([ADR-003](adr/ADR-003-modalita-task-e-resident.md)): il manifest la rifiuta.

## 5. Struttura dei progetti
Vedi [src/README.md](../../src/README.md). Agenti, nodi e testi di base sono in [workforce/](../../workforce/README.md).

## 6. Moduli di GECO.Omni usati

| Serve per | Modulo |
|---|---|
| Registro con catena di hash | `Audit.Abstractions`, `Audit.Sqlite` |
| Avvio del processo `claude` | `Providers.Anthropic.Cli` |
| Server MCP `geco-bus` | `Mcp.Abstractions`, `Mcp.Server`, `Mcp.Transport.Stdio` |
| Trascrizione dei vocali | `Audio.Whisper` |

Sono in [libreria-omni](../../../libreria-omni/README.md).

## 7. Comunicazione tra control plane e nodi
- È sempre il nodo a chiamare, via HTTP. Nessuna porta aperta sul nodo.
- Ogni nodo ha una propria chiave a 256 bit; il control plane ne conserva solo l'hash.
- `http` è ammesso solo sulla macchina locale o sulla rete Tailscale, che cifra il traffico. Altrove serve `https`.
- Il disegno iniziale prevedeva gRPC con certificati (mTLS): non realizzato, vedi [ADR-012](adr/ADR-012-protocollo-nodo-agent.md) e [ADR-015](adr/ADR-015-rete-tailscale-istruzioni-degli-agenti-e-avvio-automatico.md).
