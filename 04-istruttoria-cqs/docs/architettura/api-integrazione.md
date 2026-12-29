# API e integrazione

Descrive le API di `GECO.Omni.Cqs.Server`. Il contratto di riferimento è [`openapi-v1.json`](../api/openapi-v1.json): un test lo confronta con quello generato dal codice. Il §5, il §6, il §3.5 e parte del §8 riguardano funzioni progettate ma non realizzate.

## 1. Rapporto con la demo

La demo web ha endpoint propri sotto `/api`, pensati per la sua pagina e quasi tutti senza autenticazione. Non fanno parte di questo contratto. Il Server non espone la composizione, il salvataggio e l'attivazione delle definizioni.

## 2. Regole generali

| Tema | Comportamento |
|---|---|
| Base | `/api/v1`, JSON con nomi in `snake_case` |
| Errori | `application/problem+json` con un `codice` stabile, per esempio `PRATICA_NON_MODIFICABILE` |
| Autenticazione | `Authorization: Bearer <token>` per gli utenti, `X-Api-Key` per i sistemi |
| Tenant | ricavato dalle credenziali; un `tenant_id` nel corpo è rifiutato |
| Idempotenza | `Idempotency-Key` obbligatoria alla creazione di pratiche, documenti e istruttorie. Memoria di 24 ore, persa al riavvio. Non copre correzioni e decisioni. Per i documenti confronta nome e tipo del file, non il contenuto |
| Paginazione | `limite` (massimo 200) e `cursore` |

Non realizzati: `ETag`/`If-Match`, limite di richieste per chiave, limiti di caricamento configurabili.

## 3. Endpoint

I percorsi sono relativi a `/api/v1`.

### 3.1 Accesso, configurazione, definizioni

| Metodo | Percorso | Ruolo |
|---|---|---|
| POST | `/auth/accedi` | nessuno: restituisce il token |
| GET | `/configurazione` | tutti |
| GET | `/definizioni`, `/definizioni/{id}` | tutti |
| POST | `/definizioni/valida` | amministratore-definizioni |

### 3.2 Pratiche e documenti

| Metodo | Percorso | Ruolo | Note |
|---|---|---|---|
| POST | `/pratiche` | istruttore, sistema | crea una pratica in `bozza` |
| GET | `/pratiche` | lettura | con `formato=csv`, una riga per pratica |
| GET | `/pratiche/{id}` | lettura | |
| PATCH | `/pratiche/{id}` | istruttore | |
| DELETE | `/pratiche/{id}` | amministratore | cambia lo stato, non elimina i dati |
| POST | `/pratiche/{id}/documenti` | istruttore, sistema | `file` e `tipo_documento`, entrambi obbligatori |
| GET | `/pratiche/{id}/documenti/{doc}/contenuto` | lettura | file originale |
| DELETE | `/pratiche/{id}/documenti/{doc}` | istruttore | solo in `bozza` |

### 3.3 Istruttoria

| Metodo | Percorso | Note |
|---|---|---|
| POST | `/pratiche/{id}/istruttorie` | istruttore o sistema. Risponde `202` |
| GET | `/pratiche/{id}/istruttorie/{esec}` | stato dell'esecuzione |
| GET | `/pratiche/{id}/eventi` | avanzamento in SSE. Riprende da `Last-Event-ID` o `?dopo=` |
| GET | `/pratiche/{id}/esito` | esito completo in JSON (§7) |
| POST | `/pratiche/{id}/esito/aperto` | registra che l'operatore ha aperto l'esito |

### 3.4 Revisione umana

| Metodo | Percorso | Ruolo | Note |
|---|---|---|---|
| POST | `/pratiche/{id}/correzioni` | istruttore | motivazione di almeno 5 caratteri; avvia il ricalcolo |
| GET | `/pratiche/{id}/correzioni` | istruttore, approvatore, revisore | |
| POST | `/pratiche/{id}/decisioni` | istruttore, approvatore | `approvata`, `respinta`, `integrazione_richiesta` |
| GET | `/pratiche/{id}/decisioni` | istruttore, approvatore, revisore | |
| GET | `/pratiche/{id}/registro` | istruttore, approvatore, revisore, amministratore | voci e verifica di integrità |

### 3.5 Calcoli: progettati, non realizzati

Una simulazione della quota su dati dichiarati, senza documenti.

### 3.6 Salute

`GET /health/live` e `GET /health/ready`, fuori da `/api/v1` e senza autenticazione. Il secondo controlla solo il database.

## 4. Ruoli

| Ruolo | Può |
|---|---|
| `istruttore` | creare pratiche, caricare documenti, avviare, correggere, decidere |
| `approvatore` | leggere e decidere, anche i casi di verifica rafforzata, che gli sono riservati |
| `revisore` | leggere pratiche, correzioni, decisioni e registro |
| `amministratore-definizioni` | validare definizioni |
| `amministratore` | cancellare pratiche, leggere il registro |
| `sistema` (chiave API) | creare pratiche, caricare documenti, avviare istruttorie; mai decidere |

## 5. Webhook: progettati, non realizzati

Notifiche firmate verso altri sistemi quando un'istruttoria finisce o una pratica viene decisa. Il messaggio conterrebbe solo identificativi. Oggi un sistema esterno deve interrogare l'API.

## 6. Dati da altri sistemi: progettati, non realizzati

Un gestionale invierebbe i dati inseriti a mano, da confrontare con quelli letti nei documenti prima della firma. Oggi il Server accetta solo documenti.

## 7. Esportazione dell'esito

Il formato è definito in [`esito-pratica.v1.schema.json`](../api/esito-pratica.v1.schema.json). [`esempio-esito-pratica.v1.json`](../api/esempio-esito-pratica.v1.json) è un esempio completo del formato, con dati di fantasia. È più ricco di ciò che il Server produce oggi:

- `controlli` è sempre vuoto;
- i calcoli riportano le uscite ma non i passaggi;
- pagina e posizione dei campi non sono valorizzate;
- il fornitore `azure-openai` dell'esempio non è fra quelli supportati;
- `classe` assume solo tre valori: `proposta_di_delibera`, `integrazione`, `bloccato`.

## 8. Modi di integrazione

| Modo | Stato |
|---|---|
| Pagina operatore del Server | disponibile |
| Un gestionale crea la pratica, carica i documenti, avvia e legge l'esito | disponibile, interrogando l'API |
| Uno script carica molte pratiche e scarica gli esiti in JSON o CSV | disponibile; una sola istanza elabora la coda |
| Notifiche, confronto con dati del gestionale, casella di posta, MCP | non realizzati |
