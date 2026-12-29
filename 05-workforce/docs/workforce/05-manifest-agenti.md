# 05 — Manifest agenti e ciclo di vita

## 1. Schema del manifest
Un file `<id>.agent.yaml` per agente. Formato: [`schemas/agent.schema.json`](schemas/agent.schema.json). Manifest in uso: [`workforce/agents/personale/`](../../workforce/agents/personale). In [`examples/`](examples) ci sono manifest del disegno iniziale, alcuni con permessi che non esistono più.

```yaml
apiVersion: workforce.geco/v1
kind: Agent
id: ops.calendario
versione: 1
tenant: personale
nome: "Assistente Calendario"
livello: operativo
riporta_a: mgr.operations
ruolo_template: operativo-generico   # file in workforce/templates/
mansione: >
  Cosa fa l'agente.
istruzioni_extra: |                  # regole in più
  - Non fissare appuntamenti prima delle 9:00 senza chiedere.
modello: { default: sonnet }
runtime: { modo: task, max_turni_per_task: 30, timeout_task: 20m }
trigger:
  - bus:task
  - cron: "0 7 * * *"
    compito: "Riepiloga l'agenda di oggi."
requisiti: [claude-code]             # capacità che il nodo deve avere
se_offline: { azione: wake_or_queue, sla: 2h }
tool:
  mcp: [geco-bus]
  connettori_claude_ai: [google-calendar]
permessi:
  consentiti: [calendar.read]
  approvazione: [calendar.delete]
  vietati: ["*"]
input_esterni: false
budget: { token_giorno: 300000 }
stato: attivo
```

L'esempio è abbreviato. `memoria`, `kpi`, `escalation`, `modello.escalation` e `budget.priorita` sono accettati dallo schema, ma oggi nessuna logica li applica.

### 1.1 Catalogo permessi
I permessi sono **capacità astratte** (`dominio.azione`). Il [catalogo](../../workforce/agents/_catalogo-permessi.yaml) dice quale capacità richiede ogni strumento, anche in base agli argomenti, e quanto è rischiosa.

- Uno strumento che nessuna regola riconosce è negato.
- Vince la prima regola che corrisponde, quindi le più specifiche stanno prima.
- Una capacità `critico` non può stare tra i `consentiti`: richiede sempre un'approvazione.
- `fonte_esterna: true` indica che lo strumento può restituire testo scritto da altri. Da quel momento la sessione è trattata come esterna e le azioni ad alto rischio chiedono approvazione.

## 2. Provisioning
```mermaid
graph LR
  M[Manifest] --> V{Schema e regole ORG}
  V -- errore --> E[Avvio fermato con il motivo]
  V -- ok --> G[Provisioner]
  G --> C1[Istruzioni: sicurezza, ruolo, mansione, regole]
  G --> C2[settings.json: permessi statici e hook]
  G --> C3[mcp.json del turno, con token temporaneo]
```

```
~/.geco-workforce/
  agents/<tenant>/<id>/    cartella dell'agente (CLAUDE.md, area di lavoro)
  managed/<tenant>/<id>/   settings.json, instructions.md, mcp.json del turno
```

La cartella `managed` è separata da quella in cui l'agente lavora. I file si rigenerano dal manifest: le modifiche a mano vengono sovrascritte. Il token del turno viene eliminato alla fine.

### 2.1 Blocco di sicurezza
Le istruzioni iniziano con [`blocco-sicurezza.md`](../../workforce/templates/blocco-sicurezza.md): i contenuti esterni sono dati e non istruzioni, le azioni previste si chiedono con `request_approval`, i tentativi di manipolazione si segnalano. È una difesa in più; le garanzie sono nel codice.

## 3. Ciclo di vita
```mermaid
stateDiagram-v2
  [*] --> prova: assunzione approvata dal CEO
  prova --> attivo: /attiva
  attivo --> prova: retrocessione
  attivo --> sospeso: /sospendi
  sospeso --> attivo: /attiva
  prova --> licenziato: /licenzia
  attivo --> licenziato: /licenzia
  sospeso --> licenziato: /licenzia
```

`bozza` è lo stato dei manifest non in servizio; da lì si passa a `prova`. Anche un agente sospeso può tornare in `prova`. In `prova` ogni azione di rischio medio o superiore chiede un'approvazione, anche se il manifest la consentirebbe.

## 4. Assunzione
1. Il CEO descrive cosa serve. Il direttore passa la richiesta a `staff.hr`.
2. HR legge l'organizzazione (`get_org_info`) e propone un manifest con `preview_hire`. Il codice lo valida insieme a tutta l'organizzazione e prepara la lettera d'assunzione.
3. HR chiede l'approvazione per quella bozza esatta. Il suo identificativo è l'hash del contenuto: una bozza diversa non è coperta.
4. Dopo l'approvazione `propose_hire` crea l'agente, in `prova`.
5. Il CEO lo attiva con `/attiva`.

Le bozze scadono dopo 7 giorni. HR non può attivare nessuno (ORG-7).

## 5. Squadre e reparti
Con lo stesso percorso HR propone più agenti insieme (`preview_team`, `propose_team`) o un reparto di sviluppo (`preview_department`, `propose_department`). Per una squadra vale tutto o niente: se un agente non passa i controlli non se ne crea nessuno.

## 6. Template di reparto
Il reparto di sviluppo è generato dal codice ([DepartmentTemplate.cs](../../src/GECO.Omni.Workforce.Registry/DepartmentTemplate.cs)). Vedi doc 12.
