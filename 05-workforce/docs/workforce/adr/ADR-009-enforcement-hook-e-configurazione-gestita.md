# ADR-009 — Enforcement con hook `command` fail-closed, configurazione gestita fuori dal workspace, identità dalla sessione

**Stato:** Accettato · **Data:** 17/11/2026 · **Precisa:** ADR-005, doc 08 §3

## Contesto
ADR-005 stabilisce che le regole le applica il codice, attraverso gli hook `PreToolUse` e il PolicyEngine. Le prove preliminari hanno mostrato sei fatti del CLI 2.1.325 che cambiano il *come*:
1. un hook di tipo `http` lascia passare la tool call quando l'endpoint non risponde (fail-open);
2. un `disableAllHooks: true` nel settings di progetto spegne anche gli hook passati con `--settings`, e la cartella di progetto è quella in cui l'agente scrive;
3. il payload dell'hook non dice chi è l'agente (porta `session_id`, `cwd`, tool e argomenti);
4. una risposta `allow` dell'hook salta le richieste di permesso. Una regola `deny` statica prevale comunque, ma `allow` non va mai restituita;
5. un hook `command` blocca solo con exit 2: se l'eseguibile non esiste, bash esce con 127 e la tool call **passa** (fail-open anche per l'hook `command`);
6. un hook che supera il **proprio timeout** non blocca nulla: la tool call passa (verificato il 17/11/2026 con un hook che dorme più del timeout e un `Read` che ha restituito il file).

## Decisione
- **Hook solo di tipo `command`**: `timeout 9 "GECO.Omni.Workforce.HookRelay" "<endpoint loopback>" || exit 2`. Il relay inoltra il payload ed esce con 2 (blocco) a ogni errore; la guardia `|| exit 2` copre il caso in cui il relay non parte affatto; il `timeout` di shell fa scadere il comando **prima** del timeout dell'hook e `|| exit 2` ne fa un blocco (scadenze a scalare: relay 6 s < comando 9 s < hook 15 s). Accetta dall'endpoint solo `{}` o una negazione.
- **Configurazione gestita fuori dalla cartella dell'agente** (`ManagedConfigDirectory`), passata con `--settings`/`--mcp-config`, sempre con `--setting-sources ""` (nessun settings utente, progetto o locale) e `--strict-mcp-config`. Il runtime rifiuta di partire se la configurazione sta dentro la cartella di lavoro.
- **Identità dalla sessione**: il Runner assegna il `session_id` (`--session-id`) e lo registra (`IAgentSessionRegistry`) prima del turno; l'endpoint risolve agente e tenant da lì. Una sessione sconosciuta è negata.
- **Mai `allow`**: quando consente, il PolicyEngine risponde `{}` e la tool call deve passare anche i permessi statici (`dontAsk`). Siccome i permessi statici non fermano i tool di sola lettura, **`--tools` contiene solo i tool del manifest**: non caricato = non esiste.

## Alternative scartate
- Hook `http` diretto: più veloce (niente processo per tool call, ~155 ms risparmiati), ma fail-open.
- Identità nel comando dell'hook (`--agent X`): il comando sta nella configurazione gestita e l'agente non lo riscrive, ma la sessione resta più forte. Un processo che chiama l'endpoint da solo non ha una sessione registrata.
- `--restricted` al posto di `--setting-sources ""`: funziona anche quello (verificato), ma toglie Bash/PowerShell salvo `--tools`, e confina i tool file alle working dir. Va rivalutato per gli agenti con input esterni.

## Conseguenze
- Vantaggio: Fail-closed su ogni guasto del percorso hook; un agente non può spegnere i propri hook dalla sua cartella.
- Vantaggio: Due livelli indipendenti per i tool che scrivono: PolicyEngine e permessi statici.
- Limite: ~155 ms per tool call (avvio .NET); ~2,2 s per bloccare se l'endpoint è giù. NativeAOT del relay è l'ottimizzazione naturale se servirà.
- Ogni aggiornamento del CLI riesegue `ClaudeCodeEndToEndTests`: queste garanzie dipendono dalla semantica del CLI, che è in evoluzione.
