# libreria-omni

I moduli del framework GECO.Omni usati da [04-istruttoria-cqs](../04-istruttoria-cqs) e [05-workforce](../05-workforce/README.md). Sono librerie .NET 10 per costruire applicazioni con agenti AI: collegamento ai modelli, orchestrazione, conferma umana, registro delle azioni, valutazione delle risposte.

È un estratto: 31 moduli del framework, quelli che servono ai due progetti. Entrambi li compilano dai sorgenti, quindi questa cartella deve restare accanto alle loro.

## Autori

La libreria è un lavoro condiviso tra Alessandro Piacentini e Alessio Greco, che ha contribuito a diversi moduli, tra cui quelli `Mcp.*`, `Audit.*`, `Pricing`, `Providers.*` e `Tools.Hil`.

## Moduli

Nella colonna «Usato da», *indiretto* significa che il modulo arriva attraverso un altro modulo. I nomi sono senza il prefisso `GECO.Omni.`.

| Modulo | Cosa fa | Usato da |
|---|---|---|
| `Abstractions` | Interfacce e modelli di base: modello AI, strumento, approvazione, stato | 04 |
| `Core` | Ciclo dell'agente: chiama il modello, esegue gli strumenti, sospende e riprende | 04 |
| `Providers.OpenAi` | Collegamento alle Responses API di OpenAI | 04 |
| `Providers.OpenAi.Catalog` | Schede dei modelli OpenAI: contesto, capacità, prezzi | 04 (indiretto) |
| `Providers.ChatCompletions` | Collegamento a servizi compatibili con Chat Completions | 04 (indiretto) |
| `Providers.OpenRouter` | Collegamento a OpenRouter | 04 |
| `Providers.Anthropic.Cli` | Avvia Claude Code come processo | 05 |
| `Pricing` | Calcola il costo in base ai token | 04 (solo test) |
| `Tools.Hil.Abstractions` | Contratti per le domande a una persona | 04 (indiretto) |
| `Tools.Hil` | Strumento che sospende l'agente finché una persona risponde | 04 |
| `Memory.Abstractions` | Contratti per memoria e documenti | 04 |
| `Memory.Documents.Parsers` | Legge testo, Markdown, HTML, PDF e Word | 04 |
| `Judge.Abstractions` | Contratti per la valutazione automatica delle risposte | 04 |
| `Judge.Core` | Esegue la valutazione: controlli, modelli giudici, verdetto | 04 |
| `Judge.Rubrics` | Carica i criteri di valutazione da file JSON | 04 |
| `Istruttoria.Abstractions` | Definizione di una pratica: documenti, controlli, calcoli | 04 |
| `Istruttoria.Core` | Carica le definizioni YAML ed esegue controlli e calcoli | 04 |
| `Istruttoria.Tools` | Espone la pratica all'agente come strumenti | 04 |
| `Istruttoria.Persistenza` | Salva pratiche e documenti con EF Core | 04 |
| `Istruttoria.Persistenza.Sqlite` | Variante SQLite | 04 |
| `Istruttoria.Persistenza.PostgreSql` | Variante PostgreSQL | 04 |
| `Audit` | Registro delle azioni con catena di hash, su SQLite, per gli agenti di `Core` | 04 |
| `Audit.Abstractions` | Contratto del registro, senza dipendenze | 05 |
| `Audit.Sqlite` | Registro con catena di hash su SQLite | 05 |
| `Mcp.Abstractions` | Contratti MCP, il protocollo tra modelli e strumenti | 05 |
| `Mcp.Core` | Messaggi JSON-RPC e avvio della connessione MCP | 05 (indiretto) |
| `Mcp.Server` | Server MCP | 05 |
| `Mcp.Server.Security` | Permessi, registro e oscuramento dei segreti nel server MCP | 05 (indiretto) |
| `Mcp.Transport.Stdio` | Trasporto MCP su standard input e output | 05 |
| `Audio.Abstractions` | Contratti per audio e trascrizione | 05 (indiretto) |
| `Audio.Whisper` | Trascrizione locale con Whisper | 05 |

## Compilazione

```powershell
dotnet build GECO.Omni.Libreria.slnx
```

Serve il .NET 10 SDK; i pacchetti arrivano solo da nuget.org. La soluzione elenca 29 moduli: `Istruttoria.Persistenza.Sqlite` e `Istruttoria.Persistenza.PostgreSql` si compilano insieme al progetto 04, che li usa.

## Note

- La cartella contiene i sorgenti; i test dei moduli non sono qui.
- Alcuni moduli hanno un proprio README, scritto per il framework completo: può citare moduli non presenti qui.
