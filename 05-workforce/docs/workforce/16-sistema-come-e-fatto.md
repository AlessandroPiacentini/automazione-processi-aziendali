# 16 — Il sistema com'è fatto

Questo documento descrive ciò che esiste nel codice. Per le ragioni delle scelte vedi gli [ADR](adr/README.md); per i dettagli i documenti 03–12.

## 1. In una pagina

GECO.Workforce è un'organizzazione personale di agenti AI. Il CEO, cioè la persona che la comanda, scrive a un bot Telegram. Un programma .NET, il **control plane**:

- riceve i messaggi e li affida a un agente;
- avvia gli agenti, che sono sessioni di Claude Code con ruolo, strumenti e permessi propri;
- controlla ogni azione con regole scritte nel codice;
- chiede l'approvazione per ciò che è rischioso o ha effetto verso altri;
- registra tutto in un registro che rivela le modifiche successive;
- esegue le attività a orario. I riepiloghi non usano il modello, il briefing dell'agenda sì.

Il principio: **il modello decide cosa proporre, il codice applica le regole**.

```mermaid
graph LR
  CEO((CEO)) <--> TG[Telegram]
  TG <--> GW[Gateway, Router, comandi]
  GW <--> BUS[(Bus su SQLite)]
  BUS <--> RUN[Runner]
  RUN --> PROV[Provisioner]
  RUN --> RT[Claude Code]
  RT -->|prima di ogni strumento| HOOK[Hook]
  HOOK --> POL[PolicyEngine]
  RT <-->|geco-bus| BT[BusToolService]
  POL --> AUD[(Registro)]
  BT --> AUD
  BT --> SVC[Assunzioni, sviluppo, invii, miglioramento]
  SCH[Scheduler e nodi] --- RUN
  TRG[Orari e riepiloghi] --> BUS
```

## 2. Cosa gira dove

Tutto gira sul PC e funziona quando è acceso. L'installazione registra un'attività pianificata di Windows, non un servizio: gli agenti usano l'accesso a Claude Code, che sta nel profilo dell'utente. Il programma ascolta su `127.0.0.1:5199` e, se abilitato, sull'indirizzo Tailscale; mai su tutte le interfacce.

| Cosa | Dove |
|---|---|
| Programma installato | `%LOCALAPPDATA%\GECO\ControlPlane\`, con `appsettings.Local.json` |
| Token del bot | `%LOCALAPPDATA%\GECO\bot.token` |
| Dati | `~/.geco-workforce/` |
| Agenti, permessi, nodi | [`workforce/`](../../workforce/README.md) |

Sotto `~/.geco-workforce/`: `audit/` (registro), `state/` (bus, approvazioni, budget), `org/` (agenti assunti e stati), `agents/` (cartelle degli agenti), `managed/` (configurazione che l'agente non deve modificare), `improvement/` (proposte), `reports/` (documenti settimanali).

## 3. I componenti

Tabella completa in [src/README.md](../../src/README.md).

## 4. Il percorso di una richiesta

1. Il CEO scrive o manda un vocale, trascritto in locale. È ascoltato solo il suo ID.
2. Il **Router** gestisce risposte, comandi e `@agente`. Il resto va al direttore, che risponde o passa la richiesta. Le parole chiave e il classificatore servono solo se il direttore non è in servizio.
3. Il messaggio diventa un compito sul **bus**. Il **Runner** verifica pausa e budget, prepara la cartella e avvia una sessione con i soli strumenti del manifest.
4. Ogni strumento passa dall'**hook** al **PolicyEngine**: consentito, negato o da approvare.
5. Se serve un'approvazione l'agente la chiede. Vale per quell'agente, quello strumento e quegli argomenti, una volta sola.
6. L'agente chiude il compito. Il CEO riceve l'esito; token e passaggi sono registrati.

I messaggi e gli strumenti `geco-bus` sono descritti nel [doc 07](07-bus-e-protocollo.md).

## 5. Le regole e dove sono imposte

| Regola | Come è imposta |
|---|---|
| Vietato se non previsto | Catalogo e manifest, letti dal PolicyEngine |
| Azioni critiche sempre approvate | Non possono stare tra i permessi `consentiti`. Per assunzioni, merge, invii e appuntamenti il servizio stesso esige e consuma l'approvazione |
| Tutto è registrato | Se la scrittura fallisce, l'azione è negata |
| I contenuti esterni sono dati | Quarantena e schema chiuso (doc 08 §2) |
| Tenant separati | Dati distinti; reparti cliente rifiutati finché manca l'isolamento |
| Il miglioramento non tocca le regole | Quattro modifiche possibili, nessuna su budget, divieti o codice |
| Nessun segreto agli agenti | Credenziali del sistema in file o variabili d'ambiente; oscuramento nel registro |
| Blocco in caso di guasto | Se il PolicyEngine non risponde, lo strumento non parte |
| Configurazione protetta | Permessi e istruzioni fuori dalla cartella di lavoro dell'agente |

Limite: agenti e control plane usano lo stesso utente del sistema operativo. Il confine è fatto di regole, non di una sandbox.

## 6. L'organizzazione

Elenco degli agenti e del loro stato in [workforce/README.md](../../workforce/README.md); gerarchia nel [doc 04](04-modello-organizzativo.md). Un agente in **prova** chiede l'approvazione per tutto ciò che ha rischio medio o superiore. Solo il CEO cambia lo stato di un agente.

## 7. Funzioni principali

### 7.1 Orari e riepiloghi
- Attività a orario dichiarate nei manifest. Un riavvio non le ripete; se il PC era spento partono all'accensione, entro 2 ore.
- Riepilogo giornaliero alle 20:00 e settimanale la domenica alle 18:00, entro 6 ore se il PC era spento.

### 7.2 Assunzioni
HR propone, il CEO approva la bozza esatta, il codice crea l'agente in prova. Vedi [ADR-016](adr/ADR-016-organizzazione-viva-assunzioni-e-report.md).

### 7.3 Reparti di sviluppo
Ruoli separati e Definition of Done verificata dal codice. Il merge avviene in un worktree temporaneo, dopo l'approvazione, senza push. Vedi doc 12 e [ADR-017](adr/ADR-017-reparti-di-sviluppo-dod-e-merge-imposti-dal-codice.md).

### 7.4 Contenuti esterni e azioni in uscita
- **In ingresso:** quarantena e un registro di riferimenti, così l'agente vede un codice e non il contatto.
- **In uscita:** `send_outbound` e `book_call` partono solo dopo l'approvazione del testo esatto. Il codice controlla destinatario, consenso, link, segreti e tetto giornaliero.

Oggi questa parte non è collegata a servizi reali: CRM, social e, senza configurazione, WhatsApp usano `DisabledOutbound`; `LeadCollector` non è avviato; un collector per i social non esiste. Vedi [ADR-018](adr/ADR-018-quarantena-collector-e-azioni-in-uscita-imposte-dal-codice.md).

### 7.5 Miglioramento controllato
Proposta, valutazione, prova in ombra, approvazione, osservazione, eventuale annullamento. Vedi doc 11 e [ADR-019](adr/ADR-019-self-improvement-propone-il-codice-misura-il-ceo-approva.md).

### 7.6 Nodi
Scelta della macchina, esecuzione remota e risveglio via rete. Realizzati e testati, non usati su dispositivi reali distinti. Vedi doc 06.

## 8. Configurazione

`appsettings.json`, poi `appsettings.Local.json`, variabili d'ambiente `Workforce__...` e riga di comando. Chiavi principali sotto `Workforce`:

| Chiave | Significato |
|---|---|
| `Listen`, `Tailscale.Enabled` | Dove ascolta |
| `ConfigRoot`, `DataDirectory` | Cartella `workforce/` e cartella dei dati |
| `TimeZone`, `DoNotDisturb` | Fuso orario e ore di silenzio |
| `Telegram.CeoUserId`, `Telegram.BotTokenFile` | Unico utente ascoltato e file del token |
| `Claude.Path`, `Claude.UseClassifier`, `Claude.ClassifierModel` | Claude Code e classificatore |
| `UseScheduler`, `LocalNode` | Scheduler e nodo locale |
| `Repositories` | Repository per lo sviluppo, come `nome=percorso` |
| `DailyReportCron`, `WeeklyReportCron` | Orari dei riepiloghi |
| `WhatsApp.*`, `Outbound.*` | Canale WhatsApp, spento di default, e limiti in uscita |
| `Improvement.*`, `DisableImprovement` | Miglioramento |
| `MaxConcurrentTurns` | Sessioni contemporanee |

## 9. Stato

Il sistema è stato provato per pochi giorni con Telegram e Google Calendar. Non è in produzione. Limiti nel [README](../../README.md#stato-reale-e-limiti).
