# CRM per il contatto commerciale via email

Un CRM che tiene insieme contatti, aziende, email inviate, risposte e chiamate, e che spedisce da solo le email di primo contatto e i solleciti.
Prima di ogni invio controlla una serie di limiti; se qualcosa va storto si ferma da solo e aspetta una persona.

Autore: Alessandro Piacentini.

## Il problema

Chi cerca clienti via email di solito lavora con un foglio di calcolo e una casella di posta. I guai sono sempre gli stessi:

- si scrive due volte alla stessa persona, o a troppe persone della stessa azienda;
- si continua a sollecitare chi ha già risposto;
- si scrive a indirizzi inesistenti, e i provider iniziano a trattare il mittente come spam;
- nessuno sa quale messaggio ha portato una risposta, né perché è stato scelto un certo contatto.

Il progetto trasforma queste regole in controlli eseguiti dal programma. Un agente AI può lavorare sul CRM, ma passa dagli stessi controlli di una persona.

## Come funziona

```mermaid
graph TD
    A[Contatto] --> B[Coda di invio, chiave contro i doppioni]
    B --> C{Arresto generale attivo?}
    C -- sì --> B
    C -- no --> D{Controlli prima dell'invio}
    D -- bloccato: si riprova più tardi --> B
    D -- email non valida o disiscritto --> X[Invio fallito]
    D -- ok --> E{Modalità di prova?}
    E -- sì --> L[Solo una riga nel log]
    E -- no --> F[Invio SMTP]
    F --> G[Iscrizione alla sequenza, dopo il primo invio]
    G -- passo successivo --> B
    H[Lettura della casella IMAP] --> I{Che messaggio è?}
    I -- mancata consegna --> J[Bounce registrato]
    I -- risposta --> K[Contatto in stato Risposto]
    J -- indirizzo inesistente --> S[Sequenza interrotta]
    K --> S
    F --> M[Statistiche e controllo anomalie]
    J --> M
    K --> M
    M -- soglia superata --> C
```

SMTP è il protocollo per spedire la posta, IMAP quello per leggerla. Un *bounce* è un'email che torna indietro perché non consegnata.
Stati, soglie e codici dei controlli sono descritti in [docs/architettura.md](docs/architettura.md).

## Cosa fa

- **Contatti e aziende**: scheda con cronologia, pipeline, filtri, promemoria, chiamate ed esiti.
- **Invio**: template con segnaposto, coda, tetto giornaliero, orari d'ufficio, pausa casuale tra un'email e l'altra, link di disiscrizione sempre aggiunto.
- **Lettura della posta**: riconosce bounce e risposte e aggiorna il contatto.
- **Sequenze**: passi a distanza di giorni; si fermano se la persona risponde o si disiscrive. I passi LinkedIn diventano promemoria da fare a mano.
- **Arresto automatico**: troppi bounce, disiscrizioni, risposte negative o errori di invio fermano le spedizioni.
- **Verticali**: ogni mercato ha contatti, playbook (le regole commerciali) e interruttore propri.
- **Accesso per agenti AI**: 84 strumenti MCP, il protocollo con cui un assistente AI usa programmi esterni.
- **Registro delle decisioni AI**: cosa ha deciso l'agente, perché e con quale fiducia; poi si confronta la previsione con il risultato.

## Scelte tecniche

| Scelta | Perché | Dove |
|---|---|---|
| Limiti valutati in una sola classe | Una regola sparsa in più punti prima o poi viene saltata | [GuardrailEvaluator](src/GECO.CRM.Infrastructure/Guardrails/GuardrailEvaluator.cs) |
| Arresto ricontrollato prima di ogni email | Un giro può durare decine di minuti: deve potersi fermare a metà | [OutboundMailWorker](src/GECO.CRM.Worker/Mailing/OutboundMailWorker.cs) |
| Chiave d'idempotenza sulla coda | Ripetere la stessa richiesta non crea una seconda email | [SendJobQueue](src/GECO.CRM.Infrastructure/Repositories/SendJobQueue.cs) |
| Un blocco rimanda, non chiude | Un limite temporaneo non deve far perdere un passo della sequenza | [SequenceEngineService](src/GECO.CRM.Infrastructure/Sequences/SequenceEngineService.cs) |
| Il sistema si ferma da solo, riparte solo a mano | L'errore costa meno se si blocca subito | [AnomalyDetector](src/GECO.CRM.Infrastructure/Anomalies/AnomalyDetector.cs) |
| Bounce letti dal formato standard | Distingue l'indirizzo inesistente (5.x) dal problema temporaneo (4.x) | [BounceParser](src/GECO.CRM.Worker/Mailing/BounceParser.cs) |
| Decisioni AI in sola aggiunta, legate da hash | Una modifica a posteriori del contenuto si nota | [AgentDecisionRepository](src/GECO.CRM.Infrastructure/Repositories/AgentDecisionRepository.cs) |
| Schema email dedotto solo se i campioni concordano | Un indirizzo indovinato male diventa un bounce | [EmailPatternLearner](src/GECO.CRM.Infrastructure/EmailPatterns/EmailPatternLearner.cs) |
| Doppioni riconosciuti per email o per nome e azienda | La stessa persona arriva spesso da fonti diverse | [ContactDeduplicationService](src/GECO.CRM.Infrastructure/Seeding/ContactDeduplicationService.cs) |
| Nessuno strumento MCP riattiva gli invii | Dopo un arresto decide una persona, dal portale | [GuardrailMcpTools](src/GECO.CRM.Web/Mcp/GuardrailMcpTools.cs) |

Tecnologie: .NET 10, Blazor Server, Entity Framework Core con SQLite, MailKit, xUnit.

## Struttura

```
src/      quattro progetti: regole, dati e servizi, portale, processo in background
tests/    test unitari e di integrazione
docs/     architettura, stati e soglie
docker/   compose ed esempio di variabili
```

Dettagli: [src](src/README.md), [tests](tests/README.md), [docs/architettura.md](docs/architettura.md).

## Avvio in locale

Serve l'SDK .NET 10. Portale e worker sono due processi e **devono usare lo stesso file di database**. Il percorso predefinito è relativo alla cartella di ciascun progetto, quindi va impostato un percorso assoluto (PowerShell, in entrambi i terminali):

```powershell
$env:ConnectionStrings__CrmDb = "Data Source=C:\percorso\crm.db"   # la cartella deve esistere
dotnet run --project src/GECO.CRM.Web       # http://localhost:5030
dotnet run --project src/GECO.CRM.Worker    # secondo terminale
```

Le tabelle vengono create all'avvio. Per avere una configurazione iniziale:

```powershell
dotnet run --project src/GECO.CRM.Web -- --seed-verticals
dotnet run --project src/GECO.CRM.Web -- --seed-sequences
dotnet run --project src/GECO.CRM.Web -- --seed-forbidden-phrases
```

**Il login usa un server esterno.** Il portale delega l'accesso a un server OIDC (lo standard del "accedi con..."), che non è incluso: in [appsettings.json](src/GECO.CRM.Web/appsettings.json) c'è un indirizzo segnaposto. Per entrare servono `GecoAuth__Authority`, `GecoAuth__ClientId` e `GecoAuth__ClientSecret` di un proprio server. Senza, si possono usare la documentazione delle API (`/scalar`, solo in sviluppo) e l'endpoint `/mcp`, impostando `CRM_MCP_TOKEN`.

**L'invio parte in modalità di prova** (`DryRun: true` in [appsettings.json](src/GECO.CRM.Worker/appsettings.json) del worker): scrive nel log cosa spedirebbe e lascia l'email in coda. Le password di posta si passano solo come variabili d'ambiente. La lettura della casella è attiva anche in prova: con l'host segnaposto il worker segnala un errore a ogni giro.

**Docker**: la cartella [`docker/`](docker/) contiene compose, variabili d'ambiente e script di aggiornamento.

## Test

```powershell
dotnet test GECO.CRM.slnx
```

716 test: 301 unitari e 415 di integrazione. L'invio è provato con un server SMTP finto, senza spedire email vere.

## Limiti

- L'assegnazione delle varianti A/B ([ArmAssigner](src/GECO.CRM.Domain/Experiments/ArmAssigner.cs), [TemplateVersionService](src/GECO.CRM.Infrastructure/Experiments/TemplateVersionService.cs)) è scritta e provata, ma **non collegata agli invii**.
- Le risposte sono classificate con parole chiave e possono essere sbagliate: "non è interessante" contiene "interessante" e risulta positiva. L'esito si corregge a mano.
- La chiave contro i doppioni c'è per gli invii da MCP e dalle sequenze, non per quelli creati dal portale o dalle API.
- Un'email già in coda può partire anche se nel frattempo la persona ha risposto.
- Una nuova risposta riporta il contatto a "Risposto" anche se era già "Vinto" o con una chiamata fissata.
- Il link di disiscrizione agisce appena viene aperto: un antispam che visita i link può disiscrivere il contatto.
- Se il salvataggio fallisce subito dopo l'invio, la stessa email può ripartire.
- Con i valori predefiniti passano 14 giorni tra due email allo stesso contatto: la sequenza di esempio, con attese di 4 e 11 giorni, viene quindi rimandata.
- Le predizioni e la calibrazione hanno senso solo con abbastanza risultati reali.
