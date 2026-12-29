# Architettura

Decisioni tecniche del progetto e loro stato. Ogni voce distingue ciò che il codice fa oggi da ciò che era previsto e non è stato realizzato.

I commenti nel codice rimandano a questo documento per numero di ADR (decisione architetturale) o di paragrafo. Il contratto delle API è in [`api-integrazione.md`](api-integrazione.md).

## 1. Vista d'insieme

```mermaid
graph LR
  OP["Operatore, browser"] -->|JWT| SRV
  GES["Altro sistema"] -->|chiave API| SRV

  subgraph Prodotto["Questo progetto"]
    SRV["Cqs.Server, API, pagina operatore, coda"]
    DEMO["App.IstruttoriaDemoWeb, demo"]
    CQS["Cqs.Core, quota cedibile, screening dimostrativo"]
    DEF[("data/, definizioni, catalogo, policy")]
  end

  subgraph Libreria["../libreria-omni"]
    IST["Istruttoria.*, definizioni, estrazione, confronti, orchestratore, esito"]
    PER["Istruttoria.Persistenza"]
    AUD["Audit"]
  end

  SRV --> IST
  SRV --> CQS
  SRV --> PER
  SRV --> AUD
  SRV --> DEF
  DEMO --> IST
  DEMO --> CQS
  DEMO --> DEF
  PER --> DB[("SQLite o PostgreSQL")]
  AUD --> REG[("Registro, file SQLite")]
  SRV --> ARC[("Documenti, cartella su disco")]
  IST --> LLM["Modello linguistico, OpenRouter o OpenAI"]
```

Ciò che vale per qualunque istruttoria documentale sta nella libreria. Ciò che riguarda il credito, o il modo in cui l'applicazione viene installata, sta qui.

## 2. Decisioni (ADR)

| ADR | Decisione | Stato |
|---|---|---|
| 01 | Ordine dei passi fissato dal codice, non da un agente LLM | realizzata |
| 02 | Esito calcolato da uno stato tipizzato | realizzata |
| 03 | Gravità dei validatori come dato, non come testo | realizzata |
| 04 | Pratica persistente con EF Core | realizzata per SQLite e PostgreSQL |
| 05 | Correzioni come fatti immutabili | realizzata, con un limite |
| 06 | Registro concatenato con hash | realizzata; HMAC no |
| 07 | Impronta della configurazione | realizzata |
| 08 | Fornitori del modello intercambiabili | parziale |
| 09 | Identità e tenant solo dalle credenziali | realizzata; accesso aziendale (OIDC) no |
| 10 | API asincrona | realizzata; webhook no |
| 11 | Dati di altri sistemi come fonte dichiarata | non realizzata |
| 12 | Collocazione del codice | realizzata |
| 13 | Nessuna decisione automatica | realizzata |
| 14 | Log senza dati personali | realizzata |
| 15 | Dichiarare i controlli non eseguiti | parziale |

### ADR-01 — Orchestrazione deterministica

Nella prima versione un agente LLM sceglieva quali strumenti chiamare. A volte si fermava prima della fine e l'esito poteva cambiare da un'esecuzione all'altra. `OrchestratoreIstruttoria` esegue invece i passi in un ordine fisso. Il modello produce solo JSON vincolato a uno schema, una chiamata per documento salvo nuovi tentativi, più una per il giudice quando è attivo. A parità di dati estratti l'esito è lo stesso.

Il percorso ad agente resta nella demo, disattivato per impostazione predefinita.

### ADR-02 — Esito derivato da uno stato tipizzato

`DerivatoreEsito` trasforma i risultati dei passi in un esito: classe, titolo, motivazione, cause, segnalazioni, informazioni. La classe ha tre valori: `Verde`, `Ambra`, `Rosso`. Le regole sono al §4.

### ADR-03 — Gravità strutturata dei validatori

Stato del campo e gravità del validatore sono valori tipizzati. La nota è solo testo per l'operatore.

### ADR-04 — Persistenza

EF Core con SQLite o PostgreSQL. I documenti stanno in una cartella, con chiave (tenant, pratica, documento) e mai il nome del file. Previsti e non realizzati: SQL Server e archivi a oggetti.

### ADR-05 — Correzioni come fatti immutabili

Un valore estratto non viene sovrascritto. La correzione è un record con valore originale, valore corretto, motivazione, autore e data. Vale l'ultima correzione. Ogni correzione avvia un ricalcolo senza chiamare il modello.

Limite: il valore corretto è accettato come presente con confidenza 1 e non ripassa dai validatori formali.

### ADR-06 — Registro di tracciabilità

Una voce per avvio e fine di un'esecuzione, passi, correzioni, decisioni, apertura dell'esito e cancellazione. Ogni voce contiene l'hash SHA-256 della precedente. Il registro non contiene valori di campo né dati personali.

La verifica dice se la catena è integra, non quale voce è stata alterata. Chi può riscrivere l'intero file può ricalcolare tutta la catena: per impedirlo servirebbero una firma con chiave (HMAC) o una copia esterna dell'ultimo hash, non realizzate.

### ADR-07 — Impronta di configurazione

Ogni esecuzione salva hash di definizione, catalogo e policy, fornitore e modello, versione dell'applicazione e della libreria. Permette di sapere quale configurazione ha prodotto un esito.

### ADR-08 — Fornitori del modello

Il Server accetta `openrouter` e `openai-diretto`. Erano previsti, e mancano, un fornitore generico compatibile con OpenAI per modelli installati in azienda e Azure OpenAI. La demo confronta la dichiarazione mostrata all'utente con il fornitore configurato e non parte se differiscono.

### ADR-09 — Identità e tenant

Tenant e utente vengono dalle credenziali, mai dal corpo della richiesta: un `tenant_id` nel corpo è rifiutato. Gli utenti sono in configurazione, con password in forma di hash. L'accesso tramite un sistema di identità aziendale non è realizzato.

### ADR-10 — API asincrona

L'avvio di un'istruttoria risponde subito `202`. Il lavoro va in una coda in memoria e l'avanzamento arriva via SSE (un flusso di eventi sulla connessione HTTP). Dettagli in [`api-integrazione.md`](api-integrazione.md).

### ADR-11 — Dati di altri sistemi

L'idea era trattare i dati di un gestionale come una fonte in più, da confrontare con i documenti. Non è realizzata.

### ADR-12 — Collocazione del codice

Vedi §1.

### ADR-13 — Nessuna decisione automatica

Il sistema non assegna punteggi alle persone e non approva né respinge. "Approvata" e "respinta" esistono solo come decisione registrata di un operatore.

### ADR-14 — Log senza dati personali

I log riportano identificativi, non valori estratti. Lo verifica [`LogSenzaDatiPersonaliTests.cs`](../../tests/GECO.Omni.Cqs.Server.Tests/LogSenzaDatiPersonaliTests.cs).

### ADR-15 — Controlli non eseguiti

Se manca un servizio di screening antiriciclaggio, il passo risulta `non_eseguito` e l'esito lo riporta. Il Server ammette lista e verifica SIC fittizie solo con `Ambiente=demo`. La demo web usa sempre la lista fittizia.

Limite: nel Server anche il giudice LLM non viene eseguito, e l'esito non lo dice. La verifica SIC non è consultata da nessun passo.

## 3. Passi dell'istruttoria

| Ordine | Passo | Usa il modello |
|---|---|---|
| 1 | Riconoscimento del tipo, solo per i documenti che non lo hanno | se il nome del file non basta |
| 2 | Estrazione in parallelo, con nuovi tentativi su errori temporanei; include i validatori formali | sì |
| 3 | Completezza dei documenti | no |
| 4 | Confronti fra documenti | no |
| 5 | Screening antiriciclaggio | no |
| 6 | Giudice di coerenza, se configurato: al massimo segnala | sì |
| 7 | Calcoli | no |
| 8 | Esito | no |

L'orchestratore non si ferma al primo problema e non si sospende a metà. L'intervento umano avviene dopo, sulla pratica in revisione.

## 4. Regole dell'esito

Il primo problema in quest'ordine determina classe e titolo. La motivazione cita gli altri.

| # | Condizione | Classe | Titolo |
|---|---|---|---|
| 1 | documento illeggibile | Ambra | Ricarica richiesta |
| 2 | validatore bloccante fallito | Rosso | Bloccato — formato campo non valido |
| 3 | confronto bloccante violato | Rosso | Bloccato, con il tipo di problema |
| 4 | controllo avviato e mai concluso | Rosso | Errore — controllo non concluso |
| 5 | corrispondenza nello screening | Ambra | Verifica rafforzata |
| 6 | documenti mancanti | Ambra | Incompleto |
| 7 | calcolo sfavorevole | Rosso | Non idoneo |
| 8 | istruttoria non conclusa | Ambra | Istruttoria non conclusa |
| 9 | nessun problema | Verde | Proposta di delibera — in attesa di firma |

**Segnalazioni** e **informazioni** accompagnano l'esito senza cambiarne la classe: rilievi del giudice, confronti di gravità "attenzione", dati presenti in un solo documento, passi non eseguiti.

## 5. Estrazione e provenienza

Il testo passato al modello conserva i confini di pagina. Per ogni campo il modello restituisce valore, testo originale, pagina e confidenza. Il motore può poi cercare quel testo nel PDF per trovarne la posizione.

La confidenza è dichiarata dal modello: **non è una probabilità calibrata**. Una soglia minima è configurabile (`soglia_confidenza_minima`) ed è disattivata.

Nel Server la pagina e la posizione non vengono salvate nel database, anche se le colonne esistono.

## 6. Modello dati

Tabelle principali: pratiche, documenti, esecuzioni, campi estratti, correzioni, esiti di controlli, passi e calcoli, esiti di pratica, decisioni. Le classi sono in [`Entita.cs`](../../../libreria-omni/src/GECO.Omni.Istruttoria.Persistenza/Modello/Entita.cs). Registro ed eventi di avanzamento usano file SQLite separati, anche quando il database è PostgreSQL.

Stati della pratica:

```mermaid
stateDiagram-v2
  state "in elaborazione" as elab
  state "in revisione" as rev
  [*] --> bozza
  bozza --> elab: avvio istruttoria
  elab --> rev: esito proposto
  elab --> errore: errore tecnico
  errore --> elab: nuovo avvio
  rev --> elab: correzione o nuovo avvio
  rev --> decisa: decisione dell'operatore
  decisa --> [*]
```

Un amministratore può inoltre portare una pratica a `cancellata`. Una pratica decisa non si modifica più.

## 7. Installazione

Oggi il Server si avvia come normale applicazione .NET: una sola istanza, database e cartelle locali. Non ci sono immagini container né script di installazione. Più istanze richiederebbero una coda condivisa, perché quella attuale è in memoria.

`GET /health/live` indica che il processo risponde, `GET /health/ready` che il database è raggiungibile.

## 8. Sicurezza: cosa c'è e cosa manca

| Tema | Stato |
|---|---|
| Ruoli per endpoint, isolamento fra tenant | realizzati e coperti da test |
| Log e registro senza dati personali | realizzati |
| Chiavi fuori dal repository | sì, tramite user-secrets o variabili d'ambiente |
| HTTPS obbligatorio | da affidare a un proxy davanti al Server |
| Limiti di caricamento configurabili, antivirus | non realizzati |
| Limite di richieste per chiave | non realizzato |
| Eliminazione effettiva dei dati | non realizzata: la cancellazione cambia solo lo stato |
