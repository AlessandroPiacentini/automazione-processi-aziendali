# ADR-011 — Connettori dell'account (claude.ai) solo per gli agenti che li dichiarano, con la sola fonte di impostazioni «user»

**Stato:** Accettato · **Data:** 17/11/2026 · **Precisa:** ADR-009

## Contesto
L'agente `ops.calendario` deve usare il Google Calendar del CEO. Il connettore è quello di claude.ai (cloud), non un server nostro. Verificato col CLI 2.1.325:
- con `--setting-sources ""` (ADR-009) **nessun** connettore si carica; con `--strict-mcp-config` neppure;
- con `--setting-sources user` si caricano (Google Calendar, Gmail, Drive, Docs, CRM…) **insieme** ai plugin dell'account: ~29 server, ~59k token di contesto alla creazione della sessione (poi in cache);
- non esiste un modo di caricarne uno solo.

## Decisione
- Un manifest che dichiara `tool.connettori_claude_ai` (oggi solo `google-calendar`) fa avviare l'agente con `--setting-sources user` e **senza** `--strict-mcp-config`. Gli altri agenti restano isolati come da ADR-009.
- **Mai** le fonti `project` e `local`: sono le sole che l'agente può scrivere, quindi un `disableAllHooks` o un permesso scritto nella sua cartella continua a non avere effetto.
- Tutto ciò che il connettore porta oltre al calendario (Gmail, Drive, Docs, CRM, plugin) è **caricato ma negato due volte**: non è nel catalogo dei permessi (il PolicyEngine nega ciò che non riconosce) e non è nei permessi statici (`dontAsk`). Un test lo verifica sui nomi reali.
- I tool del connettore sono mappati alle capability: lettura libera; creazione senza invitati libera; con invitati, modifica, cancellazione e risposta a un invito (`calendar.respond`) **sempre con approvazione**, legata agli argomenti esatti.
- Il budget di `ops.calendario` sale a 300k token/giorno per il contesto del connettore.

## Conseguenze
- Vantaggio: Nessun server da scrivere né OAuth da gestire; il calendario vero da subito.
- Limite: ~60k token di contesto per sessione nuova (cache permettendo) e una superficie di tool caricati più larga del necessario (negati, ma presenti).
- Limite: Le **impostazioni dell'utente** (`~/.claude/settings.json`) valgono anche per questi agenti: se un giorno contengono hook o permessi `allow`, valgono anche per `ops.calendario`. Va riletto quel file prima di metterci hook.
- Alternativa rimandata: un MCP locale su API Google: contesto di ~4k token e nessun tool in più, al costo di un'app OAuth. Si rivaluta se il costo di contesto pesa sul piano.
