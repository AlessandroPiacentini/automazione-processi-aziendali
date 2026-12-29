# 09 — Audit e osservabilità

## 1. Registro
- Si può solo aggiungere. Ogni evento contiene l'hash del precedente, quindi una modifica successiva spezza la catena.
- Un file SQLite e una catena per ogni tenant.
- `/audit verify` ricalcola catena e dettagli e segnala il primo problema.
- Se un evento non si può scrivere, l'azione non parte.

La catena **rivela** le modifiche, non le impedisce. Chi può riscrivere l'intero file può ricalcolarla: una firma periodica esterna non è realizzata. Non c'è nemmeno una regola di conservazione automatica.

## 2. Contenuto di un evento
Tipo nel codice: [IWorkforceAudit.cs](../../src/GECO.Omni.Workforce.Abstractions/IWorkforceAudit.cs).

| Campo | Significato |
|---|---|
| Tenant, autore | Chi ha agito: CEO, agente o componente del sistema |
| Tipo, soggetto | Cosa è successo e su cosa |
| Trace, span | A quale richiesta appartiene |
| Dettagli | Dati dell'evento, con i segreti oscurati |
| Decisione | Motivazione, alternative scartate, fonti |
| Uso | Token consumati |
| Esito | Riuscito, negato, errore |

Famiglie di eventi: `message.*`, `task.*`, `tool.*`, `approval.*`, `agent.*`, `budget.*`, `security.alert`, `node.*`, `org.*`, `work.*`, `outbound.*`, `improvement.*`, `user.*`, `router.routed`.

## 3. Chi scrive cosa
| Evento | Origine | Dipende dall'agente? |
|---|---|---|
| Messaggi | Bus | No |
| Strumenti consentiti e bloccati | PolicyEngine | No |
| Token usati | Runner, dallo stream di Claude Code | No |
| Approvazioni | Gateway e PolicyEngine | No |
| Cambi dell'organizzazione | Codice del ciclo di vita | No |
| Motivazione di una decisione | Agente | Sì: il testo è suo, ma senza motivazione il messaggio è rifiutato |

## 4. Trace
Ogni richiesta apre una trace; deleghe e risposte vi restano collegate. `/trace <id>` mostra la sequenza degli eventi. L'esportazione verso strumenti esterni non è realizzata.

## 5. Domande sul registro
Il CEO può consultare trace e riepiloghi. Una ricerca in linguaggio naturale nel registro non è realizzata.

## 6. Riepiloghi
| Riepilogo | Quando |
|---|---|
| Giornaliero | Ogni giorno alle 20:00 |
| Settimanale | Domenica alle 18:00, con il confronto con la settimana prima |
| Per reparto di sviluppo | Come sopra, più un documento Markdown settimanale |

Contengono compiti completati e falliti, token, approvazioni, lavori di sviluppo e azioni bloccate. Li calcola il codice dal registro, senza un modello. Gli orari si cambiano in configurazione. Se il PC era spento, il riepilogo parte all'accensione, entro 6 ore dall'orario previsto.

## 7. Indicatori per agente
Il ciclo di miglioramento calcola dal registro compiti completati e falliti, approvazioni al primo colpo e token. I `kpi` dichiarati nei manifest oggi non sono calcolati.
