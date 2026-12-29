# ADR-010 — Fase 1 su un host unico; `geco-bus` parla col control plane via loopback con un token di turno

**Stato:** Accettato · **Data:** 16/11/2026 · **Precisa:** ADR-002, ADR-009, doc 03 §5, doc 07 §3

**Aggiornamento:** l'esecuzione su nodi remoti è descritta in ADR-014, l'ascolto sulla rete Tailscale in ADR-015.

## Contesto
La Fase 1 chiede un agente reale (`ops.calendario`) su **un solo nodo**; il multi-nodo (gRPC, mTLS, Node Registry) è Fase 2. In Fase 0 `geco-bus` scriveva le notifiche in un file JSONL: per `ask_user`, `request_approval`, `get_pending`, `complete_task` serve invece una risposta del control plane. Il server MCP è un processo figlio di `claude`, e il suo mittente non deve dipendere da nulla che l'agente possa scrivere.

## Decisione
- **Un solo processo, `GECO.Omni.Workforce.ControlPlane`**, ospita in Fase 1 control plane e nodo locale: Gateway Telegram, Router, Bus, PolicyEngine, Audit, Provisioner, Runner, endpoint dell'hook. I confini restano port (`IAgentBus`, `IAgentRuntime`, `IPolicyEngine`, …): in Fase 2 il Runner passa dietro il Node Agent senza toccare il nucleo.
- **API del bus su loopback** (`POST /bus/tools/{tool}`), stesso listener dell'hook. `geco-bus` diventa un client sottile: riceve la chiamata MCP e la inoltra.
- **Token di turno.** Prima di ogni turno il Runner genera un token casuale (256 bit), lo associa alla sessione registrata (`IAgentSessionRegistry`) e lo scrive nella `env` del `mcp.json` gestito (fuori dalla cartella dell'agente, ADR-009). L'API del bus ricava l'identità **dal token**, non da argomenti. Il token scade a fine turno. `--agent`/`--tenant` restano solo come etichetta nei log.
- Ogni chiamata a un tool `geco-bus` passa **due** controlli: l'hook `PreToolUse` (come ogni tool) e le regole del Bus (ORG-1/2/3, `decision`, scadenze, tenant), che il PolicyEngine applica sul messaggio.

## Alternative scartate
- Bus scritto direttamente da `geco-bus` su SQLite: il processo dell'agente scriverebbe nello stato del control plane.
- Identità da `--agent`/`--tenant` negli argomenti: sono nella configurazione gestita, ma un token di turno revocabile è più forte e non sopravvive al turno.
- gRPC già in Fase 1: costo senza beneficio con un solo nodo.

## Conseguenze
- Vantaggio: Un'unica unità da avviare e testare end-to-end in Fase 1.
- Vantaggio: Nessuna identità dichiarabile dall'agente, né nell'hook né nel bus.
- Limite: In Fase 2 l'endpoint del bus si sdoppia (nodo → control plane): il contratto HTTP resta lo stesso, cambia il trasporto.
