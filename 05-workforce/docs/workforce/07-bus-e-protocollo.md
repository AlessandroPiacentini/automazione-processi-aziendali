# 07 — Bus e protocollo

## 1. Formato del messaggio
Schema: [`schemas/message.schema.json`](schemas/message.schema.json). Tipo nel codice: [BusMessage.cs](../../src/GECO.Omni.Workforce.Abstractions/BusMessage.cs).
```json
{
  "id": "msg_...",
  "traceId": "trc_...",
  "spanId": "spn_...",
  "correlationId": "thr_...",
  "tenant": "personale",
  "from": "agent:ops.calendario",
  "to": "user",
  "type": "approval_request",
  "priority": "normal",
  "trust": "internal",
  "payload": {},
  "decision": {
    "motivazione": "string",
    "alternative_scartate": [],
    "input_refs": [],
    "confidenza": 0.0
  },
  "expiresAt": "2026-11-16T18:00:00Z",
  "onExpire": "skip",
  "createdAt": "2026-11-16T12:00:00Z"
}
```
Regole:
- Mittente, tenant e `trust` li imposta il sistema, mai l'agente.
- La motivazione (`decision`) è obbligatoria per delega, escalation, richiesta di approvazione e completamento.
- Domande e richieste di approvazione devono avere una scadenza e un comportamento alla scadenza.
- Se un compito nasce da un contenuto esterno, anche i messaggi che ne derivano restano marcati come esterni.

## 2. Tipi di messaggio
| Tipo | Uso |
|---|---|
| `task` | Lavoro da fare |
| `notify` | Notifica al CEO |
| `ask`, `answer` | Domanda e risposta |
| `approval_request`, `approval_result` | Richiesta di approvazione ed esito |
| `delegate`, `escalate` | Verso un riporto, verso il responsabile |
| `lateral` | Tra agenti che si sono autorizzati a vicenda |
| `progress`, `complete`, `fail` | Stato di un compito |
| `event` | Evento di sistema |

Il tipo `lateral` esiste nel codice ma non ancora nello schema JSON.

## 3. Strumenti `geco-bus`
Definiti una volta sola in [BusToolDefinitions.cs](../../src/GECO.Omni.Workforce.Domain/BusToolDefinitions.cs). Ogni agente vede solo quelli ammessi dal suo manifest.

| Gruppo | Strumenti |
|---|---|
| Verso il CEO | `notify_user`, `ask_user`, `request_approval`, `get_pending` |
| Stato del compito | `report_progress`, `complete_task`, `fail_task` |
| Tra agenti | `delegate_task`, `send_to_agent`, `escalate`, `hand_over` |
| Organizzazione | `get_org_info`, `get_departments`, `preview_hire`, `propose_hire`, `preview_team`, `propose_team`, `preview_department`, `propose_department` |
| Sviluppo | `list_work_items`, `open_work_item`, `record_verdict`, `run_verification`, `prepare_merge`, `request_merge` |
| Vendite e social | `get_lead`, `send_outbound`, `book_call` |

Le notifiche urgenti hanno un limite orario per agente. Una richiesta di approvazione scade dopo 2 ore se l'agente non indica altro, al massimo dopo 7 giorni.

## 4. Routing
Ordine per un messaggio del CEO:
1. **Risposta o pulsante** su un messaggio dell'organizzazione: va all'agente che lo ha scritto. Se c'è una sola domanda aperta, anche un testo libero vale come risposta.
2. **Comando** (`/...`) o **prefisso** (`@calendario ...`).
3. **Direttore**: tutto il resto va a `dir.generale`, che risponde o passa la richiesta con `hand_over`.

Se il direttore non è configurato o non è in servizio, al suo posto valgono:

4. **Parole chiave** in [`routing.yaml`](../../workforce/routing.yaml).
5. **Classificatore**: un modello piccolo sceglie l'agente. Sotto la confidenza di 0,75 non decide.
6. **Domanda al CEO**: «A chi lo giro?», con pulsanti.

I casi 1, 2, 4 e 6 non consumano token. Nei commenti del codice i «livelli» 3, 4 e 5 sono parole chiave, classificatore e domanda.

## 5. Uso da Telegram
- Una richiesta di approvazione mostra i valori reali che saranno usati e i pulsanti Approva, Modifica, Rifiuta, Dettagli. Con Modifica si scrive la correzione, che torna all'agente.
- Una domanda mostra le opzioni come pulsanti; si può anche rispondere a testo.
- Le notifiche a priorità bassa e gli avanzamenti sono raggruppati ogni 3 ore.
- Nella fascia «non disturbare» le notifiche non urgenti aspettano.

| Comando | Effetto |
|---|---|
| `/help` | Elenco dei comandi |
| `/oggi`, `/pendenti` | Riepilogo della giornata; domande e approvazioni aperte |
| `/org`, `/nodi`, `/nodi sveglia <nodo>` | Organigramma e macchine |
| `/trace <id>`, `/audit verify` | Storia di una richiesta; verifica del registro |
| `/budget`, `/budget calibra` | Consumi; tetti suggeriti |
| `/pausa <agente o tutti>`, `/riprendi <agente o tutti>` | Ferma e riavvia; per «tutti» chiede conferma |
| `/attiva`, `/sospendi`, `/licenzia <agente> conferma` | Stato di un agente |
| `/reparto ...` | Crea e gestisce un reparto di sviluppo |
| `/migliora ...` | Proposte di miglioramento |

## 6. Garanzie di consegna
- Un messaggio accettato è già su disco, quindi un riavvio non lo perde.
- La consegna può ripetersi; l'id evita che lo stesso messaggio entri due volte.
- Dopo 5 tentativi il messaggio è messo da parte e il CEO viene avvisato.
- Alla scadenza di una domanda o richiesta il sistema applica `onExpire` e lo registra.
