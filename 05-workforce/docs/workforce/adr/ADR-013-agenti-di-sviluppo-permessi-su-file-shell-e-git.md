# ADR-013 — Agenti di sviluppo: file solo nel worktree, Bash solo con comandi ammessi, git push solo con approvazione; il confine reale è l'utente del sistema operativo

**Stato:** Accettato · **Data:** 17/11/2026 · **Precisa:** ADR-009, doc 08 §3, doc 12

## Contesto
`ops.dev` è il primo agente con la shell e con i file. Finora gli agenti non avevano né l'una né gli altri (`--tools ""`), quindi il PolicyEngine decideva solo su tool MCP. Con `Bash`, `Read`, `Write`, `Edit` una regola sbagliata vale l'esecuzione di codice sulla macchina del CEO.

## Decisione
**1. Default deny esteso ai tool nativi.** Il catalogo dei permessi ha regole per `Bash`, `Read`, `Write`, `Edit`, `MultiEdit`, `Glob`, `Grep`; ogni altro tool nativo (`WebFetch`, `Task`, `NotebookEdit`…) non è nel catalogo ed è negato.

**2. File: solo dentro la cartella di lavoro dell'agente.** Nuova condizione `nel_workspace` sugli argomenti: il percorso, risolto rispetto al worktree, non può uscirne né con `..`, né con prefissi di dispositivo (`\\?\`), né attraversando un link simbolico o una giunzione che punti fuori. La cartella di lavoro la imposta il Runner nella sessione (`AgentSession.WorkspaceRoot`), mai l'agente. Se non è nota, nessun tool sui file è consentito.

**3. Percorsi protetti.** Scrivere in `.git` o `.claude` (hook di git, configurazione di Claude Code) equivale a far eseguire codice al prossimo comando: mappa a `fs.protected`, di rischio critico, che nessun manifest può mettere fra i consentiti. Modificare CI e infrastruttura (`.github`, `azure-pipelines*`, `Dockerfile*`) è `dev.ci_change`, di rischio alto: richiede l'approvazione.

**4. Bash: lista di comandi ammessi, non lista nera.** Un comando passa solo se **corrisponde per intero** a uno schema (condizioni `corrisponde` / `non_corrisponde`, espressioni a tempo lineare, senza backtracking, con timeout: un'espressione che non si valuta in tempo non è soddisfatta). Ammessi: `dotnet build|test|restore`, `npm ci|test|run build|run test|run lint`, `git status|diff|log|show|branch --list`, `git add`, `git commit -m "…"`, `git push <remoto> <ramo>`. Mai concatenazioni, pipe, redirezioni, sostituzioni, percorsi assoluti o `..`, `git -C`, `--git-dir`, `--no-index`, `--output`, `git config`, `git reset`, `git checkout`, `dotnet run`, `npm install`. L'elenco si allarga solo aggiungendo regole con un test.

**5. `git push`: sempre con l'approvazione del CEO** (rischio critico), **mai** su `main`, `master`, `develop`, `release*`, mai forzato, mai per cancellare un ramo remoto: questi non hanno nessuna capability e sono negati, non solo da approvare. L'approvazione è legata al comando esatto (hash degli argomenti, ADR-009).

**6. Il confine reale è l'utente del sistema operativo, non l'endpoint dell'hook.** L'idea di autenticare l'endpoint dell'hook con un token è stata esaminata e **scartata come misura di sicurezza**: la shell dell'agente gira come lo stesso utente di Windows del control plane e di Claude Code, quindi può leggere ambiente e argomenti dei processi fratelli (token di turno, identificativi di sessione) e chiamare lo stesso endpoint. Un token non cambierebbe nulla finché non c'è una separazione di utente. Le contromisure vere sono: (a) le regole 1–5, che limitano ciò che la shell può chiedere; (b) la separazione per utente o contenitore per i tenant cliente (Fase 4, doc 12), obbligatoria prima di dare la shell a un agente su un repository di un cliente.

## Conseguenze
- Vantaggio: `ops.dev` può costruire, testare, committare e proporre un push senza poter toccare nulla fuori dal suo worktree né eseguire comandi arbitrari.
- Vantaggio: I casi negati sono testati a tabella sul catalogo vero (`DevCatalogTests`: 40+ comandi pericolosi).
- Limite: `dotnet build/test` e `npm test` **eseguono il codice del progetto** (script di build, test): un repository ostile può fare danni anche con questi comandi. Per questo l'agente lavora in un worktree, mai sul repository principale, e per i repository di terzi serve la separazione per utente del punto 6.
- Limite: Un agente con la shell può ancora leggere ciò che l'utente di Windows può leggere, **tramite i comandi ammessi** (es. una build che stampa file). Il catalogo non è un sandbox: riduce la superficie, non sostituisce l'isolamento.
- Limite: L'assenza di autenticazione sull'endpoint locale dell'hook resta un limite noto finché non c'è la separazione per utente. Nessun tenant cliente riceve la shell prima.
