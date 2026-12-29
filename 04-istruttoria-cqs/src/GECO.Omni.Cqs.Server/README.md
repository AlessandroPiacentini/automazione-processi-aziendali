# Server

API REST `/api/v1`, pagina per l'operatore, database e registro. È la parte pensata come prodotto.

## Ciclo di una pratica

1. Creazione della pratica (`bozza`) e caricamento dei documenti, indicandone il tipo.
2. Avvio dell'istruttoria: la richiesta va in coda e un processo in background la esegue. L'avanzamento arriva in tempo reale (SSE).
3. La pratica passa a `in-revisione` con un esito proposto.
4. L'istruttore può correggere un campo, con motivazione. I controlli ripartono senza chiamare il modello.
5. Un istruttore o un approvatore decide: `approvata`, `respinta` o `integrazione_richiesta`. Se l'esito richiede una verifica rafforzata decide solo l'approvatore. Da qui la pratica non si modifica più.

L'elenco degli endpoint è in [`docs/api/openapi-v1.json`](../../docs/api/openapi-v1.json), confrontato con il codice da un test.

## Avvio

Il progetto non ha `launchSettings.json`. Va avviato in ambiente `Development` perché legga i user-secrets e i file della pagina operatore:

```bash
cd src/GECO.Omni.Cqs.Server
dotnet user-secrets set "GECOOmniServer:Autenticazione:ChiaveFirmaJwt" "<stringa casuale lunga>"
dotnet user-secrets set "GECOOmniServer:Llm:ApiKey" "<chiave del modello>"
ASPNETCORE_ENVIRONMENT=Development dotnet run
```

In PowerShell la variabile si imposta prima: `$env:ASPNETCORE_ENVIRONMENT = "Development"`.

Serve inoltre almeno un utente in `GECOOmniServer:Autenticazione:Utenti` (nome, hash della password, ruolo, tenant) o una voce in `ChiaviApi`; i campi sono in [`OpzioniAutenticazione.cs`](Sicurezza/OpzioniAutenticazione.cs). L'hash si ottiene chiamando `PasswordHasherPoc.CalcolaHash`: il repository non contiene un comando pronto. Le migrazioni del database si applicano all'avvio.

Senza chiave LLM funzionano login, pratiche, caricamento e registro. L'estrazione no.

## Configurazione (`GECOOmniServer`)

| Chiave | Significato |
|---|---|
| `DbProvider` | `sqlite` o `postgresql` |
| `Llm:Provider` | `openrouter` o `openai-diretto` |
| `Ambiente` | `demo`, `poc` (predefinito) o `produzione` |
| `Aml:PepFittiziaAttiva`, `Aml:SicFittizioAttivo` | ammessi solo con `Ambiente=demo`, altrimenti l'avvio è rifiutato |
| `ConcorrenzaWorker` | istruttorie eseguite insieme |

Senza lista antiriciclaggio il passo risulta `non_eseguito` e l'esito lo dichiara.

## Limiti noti

- Coda in memoria: un riavvio perde i lavori in attesa e la pratica può restare `in-elaborazione`.
- Idempotenza in memoria e solo su creazione di pratiche, documenti e istruttorie. Per i documenti confronta nome e tipo del file, non il contenuto.
- Due documenti attivi dello stesso tipo nella stessa pratica fanno fallire l'esecuzione.
- Il giudice LLM non viene eseguito, e l'esito non lo segnala.
- Pagina e posizione dei campi non vengono salvate; nell'esportazione JSON `controlli` e i passaggi di calcolo sono vuoti.
- La cancellazione cambia lo stato della pratica ma non elimina i dati.
- La necessità di una verifica rafforzata è riconosciuta dal testo dell'esito, non da un campo dedicato.
