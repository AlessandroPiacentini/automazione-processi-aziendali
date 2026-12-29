# Workforce.Runtime.ClaudeCode

Avvia Claude Code come processo e ne traduce gli eventi in tipi neutri.

- [ClaudeCodeLaunch.cs](ClaudeCodeLaunch.cs): argomenti di avvio. Carica solo gli strumenti del manifest e ignora le impostazioni scritte nella cartella di lavoro.
- [ClaudeCodeManagedSettings.cs](ClaudeCodeManagedSettings.cs): permessi statici e comando dell'hook.
- [ClaudeCodePreToolUseHandler.cs](ClaudeCodePreToolUseHandler.cs): riceve la chiamata dell'hook e interroga il PolicyEngine. Non risponde mai «consenti»: al massimo non blocca, e restano validi i permessi statici.
- [ClaudeCodeStreamTranslator.cs](ClaudeCodeStreamTranslator.cs): legge lo stream JSON, compresi i token usati.
- [ClaudeQuarantineModel.cs](ClaudeQuarantineModel.cs), [ClaudeIntentClassifier.cs](ClaudeIntentClassifier.cs): chiamate singole senza strumenti.

Gli agenti che usano un connettore dell'account, come Google Calendar, caricano anche le impostazioni utente: vedi [ADR-011](../../docs/workforce/adr/ADR-011-connettori-dell-account-per-gli-agenti-che-li-dichiarano.md).
