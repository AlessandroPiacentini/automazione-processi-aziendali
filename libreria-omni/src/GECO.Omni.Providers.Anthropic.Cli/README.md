# GECO.Omni.Providers.Anthropic.Cli

Client per Claude Code in modalita' headless (`claude --print --output-format json`). Spawna il CLI come sottoprocesso e mantiene sessioni vive via `--resume`, evitando di dover gestire bearer token API e sfruttando l'intera macchina di Claude Code (CLAUDE.md hierarchy, tool builtin, MCP servers).

## Scopo

Diversamente dagli altri provider (`Providers.OpenAi`, `Providers.Anthropic`, `Providers.Ollama`), questo pacchetto **non** implementa `IAiResponsesClient`: espone invece un'astrazione dedicata `IClaudeCliClient` con primitive `AskAsync` / `AskInAsync` / `ResetSession`. Il motivo e' che Claude Code non e' un raw LLM call ma un agente completo con la propria orchestrazione interna, la propria gestione tool, il proprio rendering progressivo — incapsularlo dietro `IAiResponsesClient` (un singolo turn LLM con tool calls esposti) sarebbe una violazione astrattiva. L'uso primario e' come **nodo agente** in scenari multi-agente (un `INodeAgent` di `GECO.Omni.Nodes.AnthropicCli`, quando presente) oppure come bridge vocale: l'utente parla, il client invia il prompt a Claude Code, riceve la risposta finale come testo, la passa a TTS. **IN scope**: spawn processo con encoding UTF-8, gestione stdin (il prompt arriva via stdin per superare il limite Win32 di ~32K caratteri sulla command line), resume sessioni per riusare la cache del CLAUDE.md, supporto MCP config, allowedTools filtering, append system prompt, auto-detect di `bash.exe` per Git-for-Windows (env var `CLAUDE_CODE_GIT_BASH_PATH`), parsing del JSON di output con costi/tokens/turns. Anche la **generazione pura**: risposta JSON validata da uno schema (`--json-schema` → `ClaudeResponse.StructuredOutput`), prompt di sistema sostituito o lungo (via file temporaneo), nessuno strumento, nessuna sessione, e lo **streaming** dell'avanzamento (`StreamAsync`, `--output-format stream-json`). **OUT of scope**: integrazione nel loop `AgentOrchestrator`, gestione di approval interactive (`--dangerously-skip-permissions` e' usato per default, override-abile). Dipendenze: solo `Microsoft.Extensions.Configuration.*` e `Microsoft.Extensions.Logging.Abstractions`.

## Generazione pura: schema, prompt di sistema, streaming

Per usare Claude Code come generatore headless (richiesta → JSON conforme a uno schema), senza strumenti né sessione, si passano le opzioni **per chiamata** (`ClaudeCliCallOptions`), oppure le stesse come impostazioni di default:

```csharp
var r = await client.AskAsync(richiesta, new ClaudeCliCallOptions
{
    SystemPrompt     = promptDiSistema,     // sostituisce quello di default; se lungo va su file temporaneo
    JsonSchema       = schemaJson,          // --json-schema
    Tools            = [],                  // --tools ""  (nessuno strumento)
    StrictMcpConfig  = true,                // nessun server MCP
    PersistSession   = false,               // --no-session-persistence, niente --resume
    BypassPermissions = false,              // senza strumenti non serve
    MaxBudgetUsd     = 0.50m,
    Effort           = "low",
}, ct);
if (!r.IsError && r.StructuredOutput is { } json) { /* oggetto validato */ }
```

Streaming dell'avanzamento: `await foreach (var ev in client.StreamAsync(cwd: null, richiesta, opzioni, ct))` — un evento per riga di `stream-json` (`ev.Type`, `ev.Text` per i testi dell'assistente o i delta con `IncludePartialMessages`, `ev.Raw` per il resto); l'ultimo evento porta sempre `ev.Result`, la stessa `ClaudeResponse` della chiamata non in streaming (anche in caso di errore, timeout o annullamento).

Argomenti esatti: `ExtraArguments` (`string[]`) passa ogni elemento come un argomento, spazi e valori vuoti compresi; `ExtraArgs` (stringa spezzata sugli spazi) resta per compatibilità.

## Utilizzo

Registrazione code-first:

```csharp
using GECO.Omni.Providers.Anthropic.Cli;
using GECO.Omni.Providers.Anthropic.Cli.Extensions;

services.AddAnthropicCliClient(s =>
{
    s.ClaudePath        = @"C:\Users\me\AppData\Roaming\npm\claude.cmd";
    s.WorkspaceRoot     = @"D:\Source\MyProject";
    s.Model             = "claude-sonnet-4-6";
    s.TimeoutSeconds    = 180;
    s.BypassPermissions = true;
    s.McpConfigPath     = @"D:\Source\MyProject\.mcp.json";
    s.AllowedTools      = ["Read", "Grep", "Glob", "Bash"];
    s.AppendSystemPrompt = "Rispondi sempre in italiano discorsivo.";
});
```

Configurazione via `appsettings.json` (sezione `GECOOmni:Providers:Anthropic:Cli`):

```jsonc
{
  "GECOOmni": {
    "Providers": {
      "Anthropic": {
        "Cli": {
          "ClaudePath":        "claude",
          "WorkspaceRoot":     "D:\\Source\\MyProject",
          "Model":             "claude-sonnet-4-6",
          "TimeoutSeconds":    180,
          "BypassPermissions": true,
          "McpConfigPath":     "D:\\Source\\MyProject\\.mcp.json",
          "AllowedTools":      [ "Read", "Grep", "Glob", "Bash" ],
          "AppendSystemPrompt": "Rispondi sempre in italiano discorsivo."
        }
      }
    }
  }
}
```

Registrazione con bind automatico dalla sezione:

```csharp
services.AddAnthropicCliClient(builder.Configuration);
```

Consumer tipico:

```csharp
public sealed class VoiceTurnHandler(IClaudeCliClient claude)
{
    public async Task<string> HandleAsync(string userUtterance, CancellationToken ct)
    {
        var response = await claude.AskAsync(userUtterance, ct);
        if (response.IsError)
            return $"Errore: {response.ErrorDetail}";

        // response.Text e' il reply finale, ready per TTS
        return response.Text;
    }
}
```

## Superficie pubblica principale

- `IClaudeCliClient` — interfaccia: `AskAsync(prompt, ct)`, `AskInAsync(cwd, prompt, ct)`, `ResetSession(cwd?)`.
- `ClaudeCliClient` — implementazione concreta. Mantiene una `ConcurrentDictionary<string, string>` di session id per-cwd: la prima `AskInAsync(cwd, ...)` su un cwd nuovo avvia una sessione, le successive aggiungono `--resume <id>` mantenendo cache della CLAUDE.md hierarchy.
- `ClaudeCliSettings` — record settings: `ClaudePath`, `WorkspaceRoot`, `Model`, `TimeoutSeconds`, `BypassPermissions`, `ExtraArgs`, `McpConfigPath`, `AllowedTools[]`, `AppendSystemPrompt`, `GitBashPath`. Costante `SectionName = "GECOOmni:Providers:Anthropic:Cli"`.
- `ClaudeResponse` — risultato singola invocazione: `Text`, `SessionId`, `NumTurns`, `CostUsd`, `InputTokens`, `OutputTokens`, `IsError`, `ErrorDetail`.
- `ClaudeCliArgBuilder` — helper interno che compone l'array di argomenti CLI a partire da settings + sessione opzionale (testabile in isolamento).
- `AnthropicCliExtensions.AddAnthropicCliClient` — extension method (overload code-first o `IConfiguration` bind).

## Scenari ipotetici

1. **Voice agent su Claude Code** — un bot vocale (cattura microfono via `Audio.Windows`, transcribe via `Audio.Whisper`) gira sul desktop dello sviluppatore. Ogni turno: l'utterance trascritta diventa `prompt`, `claude.AskInAsync(cwd: projectRoot, prompt)` riusa la stessa sessione, ottenendo continuita' conversazionale e cache CLAUDE.md hot. La risposta finale viene sintetizzata via SAPI. Nessuna API key Anthropic in chiaro nel processo .NET — il CLI gestisce l'autenticazione via il suo subscription login.

2. **MCP server gateway** — l'host configura `McpConfigPath` puntando a un `.mcp.json` con i propri server MCP custom (es. un server per Mongo aziendale, uno per ticketing JIRA). Quando Claude Code parte, carica i server e li espone come tool. L'agente .NET puo' cosi' delegare a Claude task che richiedono questi tool senza implementarli in-process.

3. **Sub-agent execution in pipeline** — un Worker batch elabora ticket. Per ogni ticket, chiama `claude.AskInAsync(cwd: ticketDir, prompt: ticketDescription)` con `AllowedTools = ["Read", "Grep", "Bash"]` (read-only). Claude analizza il ticket nel suo cwd, produce un summary strutturato. Il Worker `ResetSession(ticketDir)` a fine ticket per evitare context cross-pollution sul ticket successivo.

## Design notes

- Il prompt **viene sempre passato via stdin** (non come argomento CLI) per superare il limite Win32 di ~32K caratteri sulla command line. La pipeline e' bidirezionale: stdout/stderr letti in modo async tramite `OutputDataReceived` / `ErrorDataReceived`.
- `_sessionIdsByCwd` e' indicizzato per cwd normalizzato (full path, `OrdinalIgnoreCase`): cwd diversi mantengono sessioni indipendenti. Tipico in scenari multi-progetto sulla stessa macchina dev.
- `BypassPermissions = true` aggiunge `--dangerously-skip-permissions`: per default si assume che chi avvia il subprocess sappia cosa sta facendo. In ambienti dove serve UI di approval, mettere a false e configurare gli `AllowedTools` con una whitelist stretta.
- L'auto-detect di `GitBashPath` cerca nei path canonici di Git-for-Windows (`C:\Program Files\Git\bin\bash.exe` e simili) e popola la env var `CLAUDE_CODE_GIT_BASH_PATH` solo nel subprocess — non modifica l'environment del processo .NET host.
- Se `McpConfigPath` punta a un file inesistente, la flag `--mcp-config` viene omessa silenziosamente (con warning) invece di far fallire il subprocess: il CLI parte senza MCP ma comunque funziona.
- L'output JSON e' parsed in `ClaudeResponse` cercando i campi `result`, `session_id`, `num_turns`, `total_cost_usd`, `input_tokens`, `output_tokens`; tolleranza ai cambi di schema CLI: campi mancanti diventano null senza throw.
