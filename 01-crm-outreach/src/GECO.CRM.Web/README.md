# GECO.CRM.Web

Il portale, le API e la porta d'ingresso per gli agenti AI.

## Portale

Pagine in [Components/Pages](Components/Pages): riepilogo, contatti, aziende, pipeline, outreach (campagna, bounce e interruttore degli invii), coda, template, chiamate, promemoria, verticali, statistiche, audit delle decisioni AI, impostazioni.
Il riquadro "Andamento nel tempo" delle statistiche è un segnaposto.

## API

Rotte sotto `/api` in [Endpoints](Endpoints), protette dal login. Fa eccezione `/unsubscribe/{id}`, il link di disiscrizione, che deve funzionare senza login. In sviluppo la documentazione è su `/scalar`.

## Strumenti MCP

84 strumenti in [Mcp](Mcp), esposti su `/mcp`. Un assistente AI può cercare contatti, accodare email, leggere risposte, registrare decisioni e aprire segnalazioni.
Si entra con il token `CRM_MCP_TOKEN` o con un token del server di login ([McpBearerAuthHandler](Mcp/McpBearerAuthHandler.cs)).
Un agente può fermare gli invii, non riattivarli. Allo stesso modo può aggiungere una frase vietata, non toglierla.

## Configurazione

| Chiave | Uso |
|---|---|
| `ConnectionStrings__CrmDb` | File SQLite, lo stesso del worker |
| `Database__AutoMigrate` | Crea e aggiorna le tabelle all'avvio (predefinito: sì) |
| `GecoAuth__Authority`, `__ClientId`, `__ClientSecret` | Server di login OIDC esterno, non incluso |
| `CRM_MCP_TOKEN` | Token per `/mcp` |
| `CRM_EMAIL_VERIFY_API_KEY` | Servizio esterno di verifica email, facoltativo |

## Comandi

Si lanciano con `dotnet run --project src/GECO.CRM.Web -- <comando>`; il programma esegue e termina ([Program.cs](Program.cs)).

`--seed-verticals`, `--seed-sequences`, `--seed-forbidden-phrases` creano la configurazione iniziale.
`--import --seed-dir <cartella>` importa contatti da file, non inclusi.
`--dedupe-contacts` unisce i doppioni **senza chiedere conferma**; per un'anteprima c'è lo strumento MCP `outreach_find_duplicates`.
`--backfill-aziende`, `--backfill-activities`, `--backfill-template-versions` completano dati di versioni precedenti.
