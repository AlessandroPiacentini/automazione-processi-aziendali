# Istruttoria documentale per la cessione del quinto

Il sistema legge i documenti di una pratica di finanziamento, ne estrae i dati indicando da dove li ha presi, applica controlli e calcoli scritti in file di configurazione e propone un esito motivato. Nel prodotto (`Cqs.Server`) la decisione finale è sempre di una persona.

## Il problema

La cessione del quinto (CQS) è un prestito rimborsato con una trattenuta sullo stipendio o sulla pensione. Prima della delibera qualcuno deve aprire una decina di documenti (busta paga, certificazione unica, estratto conto, contratto, polizza), ricopiare i valori, verificare che coincidano e calcolare la rata massima ammessa. È lavoro ripetitivo, e una differenza fra due documenti può sfuggire.

Qui il modello linguistico (LLM) legge i documenti. Confronti, calcoli ed esito sono codice deterministico: a parità di dati estratti il risultato è lo stesso.

## Flusso

Ordine reale dei passi, da [`OrchestratoreIstruttoria`](../libreria-omni/src/GECO.Omni.Istruttoria.Core/Orchestrazione/OrchestratoreIstruttoria.cs):

```mermaid
graph TD
  A["Caricamento documenti"] --> B["Estrazione dei campi con LLM, valore, testo originale, pagina, confidenza"]
  B --> C["Validatori formali, codice fiscale, IBAN"]
  C --> D["Completezza dei documenti"]
  D --> E["Confronti fra documenti"]
  E --> F["Screening antiriciclaggio, dimostrativo"]
  F --> G["Giudice LLM, solo nella demo, può segnalare, non bloccare"]
  G --> H["Calcolo della quota cedibile"]
  H --> I["Esito proposto con tutte le cause"]
  I --> J["Server: l'operatore corregge o decide"]
  J -->|"correzione: ricalcolo senza LLM"| D
```

I passi proseguono anche quando uno trova un problema: l'esito è uno solo, ma elenca tutte le cause. Al ricalcolo il valore corretto a mano non ripassa dai validatori formali (vedi Limiti).

## Funzioni e scelte tecniche

| Funzione | Come è fatta | Dove |
|---|---|---|
| Prodotti in YAML | Documenti richiesti, campi, validatori, confronti e calcoli stanno in un file per prodotto. 12 definizioni; la più completa è la CQS. | [`data/definizioni/prodotti`](data/definizioni/prodotti), [`cqs.yaml`](data/definizioni/prodotti/cqs.yaml) |
| Estrazione | Risposta del modello vincolata a uno schema JSON. Ogni campo porta testo originale, pagina e confidenza. | [`SchemaGuidataEstrattoreFactory.cs`](src/GECO.Omni.Cqs.Server/Istruttorie/SchemaGuidataEstrattoreFactory.cs) |
| Controlli deterministici | Validatori formali e confronti fra documenti: uguaglianza, tolleranza, espressione, scadenza. | sezione `confronti` di [`cqs.yaml`](data/definizioni/prodotti/cqs.yaml) |
| Quota cedibile | Un quinto del netto, cumulo con altre trattenute, minimo vitale per i pensionati. Restituisce i passaggi. | [`QuotaCedibileCalculator.cs`](src/GECO.Omni.Cqs.Core/Quota/QuotaCedibileCalculator.cs) |
| Correzioni | Il valore estratto non viene sovrascritto: la correzione è un nuovo record con autore e motivazione, e fa ripartire i controlli senza richiamare il modello. | [`Correzioni/`](src/GECO.Omni.Cqs.Server/Correzioni) |
| Registro | Ogni voce contiene l'hash SHA-256 della precedente: una modifica successiva si rileva. Non contiene i valori dei campi. | [`Registro/`](src/GECO.Omni.Cqs.Server/Registro) |
| Impronta di configurazione | Ogni esecuzione salva hash di definizione, catalogo e policy, più il modello usato. | [`ImprontaConfigurazione.cs`](src/GECO.Omni.Cqs.Server/Registro/ImprontaConfigurazione.cs) |
| Idempotenza | Ripetere la stessa creazione con la stessa `Idempotency-Key` non crea duplicati. In memoria, 24 ore. | [`Idempotenza.cs`](src/GECO.Omni.Cqs.Server/Errori/Idempotenza.cs) |
| Accesso | JWT per gli utenti, `X-Api-Key` per i sistemi. Ruoli per endpoint; il tenant viene solo dalle credenziali. | [`Sicurezza/`](src/GECO.Omni.Cqs.Server/Sicurezza) |
| Persistenza | EF Core su SQLite o PostgreSQL, a scelta in configurazione. Registro ed eventi restano su file SQLite. | [`ServerOptions.cs`](src/GECO.Omni.Cqs.Server/ServerOptions.cs) |
| Qualità delle immagini | Misura di nitidezza e inclinazione, con test e corpora dedicati. **Non è collegata** alla demo né al Server, che rifiutano le immagini come illeggibili e chiedono di ricaricarle. | [`QualitaImmagine.cs`](src/GECO.Omni.Cqs.Core/Validazione/QualitaImmagine.cs) |

## Demo e prodotto

| | `App.IstruttoriaDemoWeb` | `Cqs.Server` |
|---|---|---|
| Scopo | mostrare il motore dal vivo e comporre definizioni | API REST e pagina per l'operatore |
| Dati | in memoria, persi al riavvio | database e archivio su disco |
| Accesso | nessun login; chiave solo per salvare definizioni | utenti, ruoli, chiavi API |
| Approvazione | assente: si ferma alla proposta | operatore autenticato, registrata |
| Giudice LLM | attivo | non collegato |

La demo contiene anche un percorso precedente, guidato da un agente LLM, che si attiva con `GECOOmniDemo:UsaOrchestratoreDeterministico=false`. Solo lì l'approvazione umana è simulata: il codice risponde "approvo" a nome di `demo-auto` ([`Program.cs`](src/GECO.Omni.App.IstruttoriaDemoWeb/Program.cs)).

## Struttura

- [`src/`](src/README.md): i cinque progetti applicativi.
- [`tests/`](tests/README.md): test automatici.
- [`tools/`](tools): tre generatori di documenti sintetici.
- [`data/`](data/README.md): definizioni, policy, casi dimostrativi, corpora.
- [`docs/architettura`](docs/architettura/architettura.md): decisioni e [API](docs/architettura/api-integrazione.md), con ciò che è solo progettato indicato come tale.
- [`rubrics/`](rubrics): criteri del giudice LLM.

Il motore generico `GECO.Omni.*` è in `../libreria-omni` e viene compilato dai sorgenti ([`Directory.Build.props`](Directory.Build.props)): la cartella deve stare accanto a questa. Non serve alcun feed privato.

## Avvio locale

Serve l'SDK .NET indicato in [`global.json`](global.json). I comandi derivano dalla lettura del codice.

**Demo**, su `https://localhost:60159` e `http://localhost:60160`:

```bash
cd src/GECO.Omni.App.IstruttoriaDemoWeb
dotnet user-secrets set "GECOOmni:Providers:Llm:ApiKey" "<chiave OpenRouter>"
dotnet run
```

Senza chiave la pagina si apre e funzionano catalogo, casi d'esempio, composizione e validazione delle definizioni. L'istruttoria risponde che manca la chiave. Con la chiave, il testo dei documenti viene inviato al fornitore del modello.

**Server**: non ha utenti predefiniti. Vanno configurati almeno una chiave di firma JWT e un utente o una chiave API; i passi sono nel [README del Server](src/GECO.Omni.Cqs.Server/README.md). Senza chiave LLM funzionano login, pratiche, caricamento e registro, non l'estrazione.

## Test

1.064 test: 464 Motore, 213 Core, 160 Parità, 156 demo web, 40 Tools, 31 Server. Sono esclusi i test di Certification, che chiamano un modello a pagamento, e quelli Playwright, che usano un browser. Dettagli in [`tests/README.md`](tests/README.md).

## Limiti

- **Nessun uso con clienti dichiarabile.** Il progetto è stato provato su documenti sintetici.
- **Documenti di fantasia.** Persone e pratiche sono generate. Alcune banche, finanziarie e assicurazioni reali compaiono solo come testo illustrativo, senza alcun rapporto con il progetto.
- **Antiriciclaggio e SIC dimostrativi.** La lista di persone esposte è fittizia e la verifica SIC (sistemi di informazioni creditizie) è un segnaposto che nessun passo usa. Il Server rifiuta l'avvio se sono attivi con `Ambiente` diverso da `demo`; la demo web usa sempre la lista fittizia.
- **Caso 07 non funzionante**: il giudice non segnala l'incoerenza prevista ([indice dei casi](data/demo_per_caso/00-INDICE.md)).
- **Immagini non lette** dalle due applicazioni.
- **Una sola istanza del Server**: la coda dei lavori è in memoria e si perde al riavvio.
- **Correzioni**: il valore inserito dall'operatore non viene ricontrollato dai validatori formali.
- **Confidenza dichiarata dal modello**: non è una probabilità misurata.
- **Numeri nella pagina della demo**: tempi e risparmi mostrati sono stime, non misure.
