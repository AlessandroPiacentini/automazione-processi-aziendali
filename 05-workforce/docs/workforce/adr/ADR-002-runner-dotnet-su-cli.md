# ADR-002 — Runner .NET che invoca il CLI `claude`

**Stato:** Accettato — confermato dalle prove preliminari del 17/11/2026 · **Data:** 16/11/2026

## Contesto
L'Agent SDK ufficiale esiste per TypeScript e Python, non per .NET. Lo stack del progetto è .NET 10.

## Decisione
L'adapter `Runtime.ClaudeCode` implementa `IAgentRuntime` avviando il processo `claude` in modalità headless (`-p`, `--output-format stream-json`, `--resume`, `--model`, `--mcp-config`, `--strict-mcp-config`, `--append-system-prompt`) nella cartella agente generata dal Provisioner, e parsando lo stream di eventi.

## Alternative scartate
- Sidecar Node/Python con Agent SDK: un runtime in più da gestire su ogni nodo; da rivalutare se il CLI non espone qualcosa di necessario.
- Chiamate dirette alle API Messages con OAuth del piano: non consentito dalla policy.

## Conseguenze
- Dipendenza dal formato `stream-json` → test di contratto e versione minima del CLI verificata all'avvio del Node Agent.

## Esito delle prove preliminari (17/11/2026)
Confermato con il CLI 2.1.325: `stream-json` espone tutto ciò che serve (sessione, token nelle quattro voci, negazioni, utilizzo del piano in `rate_limit_event`). Il sidecar con Agent SDK non serve. Due precisazioni alla decisione:
- l'adapter riusa `GECO.Omni.Providers.Anthropic.Cli` (processo, stdin, timeout, parsing) invece di reimplementarlo, con un client nuovo per turno;
- agli argomenti si aggiungono `--session-id` (sessione scelta dal Runner), `--setting-sources ""` + `--settings`, `--tools`, `--disable-slash-commands`, `--permission-mode dontAsk`, `--no-chrome` (ADR-009). `--bare` è escluso, perché accetta solo API key.
