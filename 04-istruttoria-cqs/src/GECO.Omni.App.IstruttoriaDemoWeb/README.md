# Demo web

Pagina unica per caricare una cartella di documenti, o scegliere un caso d'esempio, e seguire l'istruttoria mentre avviene. Permette anche di comporre e validare definizioni di prodotto. Non è il prodotto: non ha login e tiene le pratiche in memoria.

## Percorsi di esecuzione

- **Predefinito**: orchestratore deterministico. Si ferma alla proposta di esito, senza alcuna approvazione. I pannelli di dettaglio (checklist, calcolo, traccia) non ricevono eventi in questo percorso.
- **Agente LLM** (`GECOOmniDemo:UsaOrchestratoreDeterministico=false`): il modello sceglie quali strumenti chiamare. La richiesta di approvazione umana riceve una risposta automatica dal codice, a nome di `demo-auto`. È una simulazione.

## Endpoint principali

| Endpoint | Uso |
|---|---|
| `POST /api/upload` | carica i file: massimo 60, 20 MB ciascuno, 80 MB in tutto |
| `GET /api/istruisci` | avvia l'istruttoria e invia gli eventi in tempo reale (SSE) |
| `GET /api/esempi` | casi di [`data/demo_per_caso`](../../data/demo_per_caso/00-INDICE.md) |
| `/api/definizioni/*` | elenco, validazione, composizione, attivazione |

`POST /api/definizioni/salva` richiede l'intestazione `X-Admin-Key`; se la chiave non è configurata l'operazione è rifiutata. La definizione attiva vale per tutto il processo, quindi per tutti gli utenti collegati.

## Configurazione

- Chiave del modello: `GECOOmni:Providers:Llm:ApiKey` nei user-secrets, oppure variabile d'ambiente `GECOOmni__Providers__Llm__ApiKey`.
- Fornitore e modello: sezione `GECOOmniDemo:Llm` di [`appsettings.json`](appsettings.json).
- Il blocco `Onesta` dichiara all'utente dove finiscono i dati. Se non coincide con il fornitore configurato l'applicazione non parte.

Lo screening antiriciclaggio usa sempre una lista fittizia. Tempi e risparmi mostrati nella pagina sono stime.
