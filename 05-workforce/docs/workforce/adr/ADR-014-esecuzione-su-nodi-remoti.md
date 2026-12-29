# ADR-014 — Esecuzione su nodi remoti: il Runner resta sul control plane, sul nodo gira solo Claude Code

**Stato:** Accettato · **Data:** 17/11/2026 · **Precisa:** ADR-004, ADR-010, ADR-012, ADR-013, doc 06

**Aggiornamento:** il limite «solo loopback» è superato da ADR-015 (rete Tailscale).

## Contesto
Il doc 06 prevede che un task giri su un nodo scelto dallo Scheduler, anche spento (Wake-on-LAN), e che se il nodo cade il task riparta altrove. Il Runner, il PolicyEngine, l'hook e l'API del bus hanno però senso **una volta sola**, sul control plane: duplicarli su ogni nodo moltiplicherebbe il nucleo che deve restare piccolo e immutabile (ADR-005).

## Decisione
- **Sul nodo gira soltanto Claude Code** (più HookRelay e `geco-bus`, i suoi processi figli). Runner, Provisioner, PolicyEngine, audit, bus e bilancio dei token restano sul control plane. L'hook e il bus del turno puntano al control plane (HTTP, ADR-010/012).
- **Un solo meccanismo: i comandi.** Il control plane mette in coda per il nodo comandi tipizzati (`run`, `cancel_run`, `prepare_workspace`, `describe_changes`, `wake`); il nodo li ritira con la `poll` (pull, nessuna porta aperta) e risponde con `POST …/commands/{id}/result`. Gli eventi di un turno tornano a gruppi con `POST …/runs/{id}/events`; il turno termina sempre con un `AgentRunCompleted`.
- **Il Provisioner genera, il nodo materializza.** Il comando `run` porta CLAUDE.md, permessi statici e token di turno; il nodo scrive `settings.json` (hook con `timeout 9 … || exit 2`, ADR-009) e `mcp.json` in una cartella **fuori** da quella in cui l'agente scrive, e a fine turno toglie il token dal disco.
- **Il nodo non si fida del comando per tutto.** Gli indirizzi dell'hook e del bus devono coincidere con il control plane configurato; identificativi senza separatori di percorso; tool nativi noti; token di turno ≥ 32 caratteri; server MCP solo quelli configurati sul nodo; la cartella di lavoro dentro la cartella dell'agente **su quel nodo**; i repository si nominano, non si scelgono per percorso; gli errori riportano il tipo, non il messaggio.
- **Il worktree sta sul nodo** (il repository è lì). `RoutingWorkspaceProvider` instrada al nodo; la radice nella sessione è il percorso del nodo, quindi il confinamento dei file (ADR-013) vale anche lì, ma **solo lessicale**: i link simbolici non si controllano dal control plane.
- **Wake-on-LAN dal relay.** Il pacchetto lo invia il nodo `via` del manifest (un dispositivo sempre acceso sulla LAN del bersaglio) con il comando `wake`, solo se è configurato come relay. Un VPS in datacenter non può.
- **Nodo caduto = task rimesso in coda, non fallito.** Se il nodo sparisce a metà turno il turno termina con `NodeLost`; il Runner **non** riporta un fallimento al committente: dimentica la sessione (stava sul nodo perso), rimette il messaggio sul bus e lo Scheduler lo riassegna. Dopo `MaxAttempts` interruzioni il task fallisce con un avviso al CEO. Un nodo che resta vivo ma non è più assegnatario del task (annullamento, requeue) lo viene a sapere dall'heartbeat e interrompe Claude: il turno si chiude con un esito esplicito.
- **Interruttore.** Tutto vale solo con `Workforce:UseScheduler`; spento, il Runner è quello di Fase 1.

## Alternative scartate
- Runner su ogni nodo: nucleo duplicato, audit e budget da riconciliare.
- Il nodo esegue «task» interi con un proprio Runner: stesso problema, e il requeue ripartirebbe da un checkpoint che nessuno sa interpretare.
- Hook locale al nodo: la decisione di sicurezza uscirebbe dal control plane.

## Conseguenze
- Vantaggio: Il criterio di accettazione della Fase 2 è provato con tre nodi veri su HTTP e con il Claude Code vero su un nodo remoto.
- Limite: **Oggi funziona solo su loopback**: l'hook e il bus portano argomenti dei tool e token di turno, e non hanno TLS (ADR-012). Un nodo su un'altra macchina richiede TLS o rete privata: è la prima decisione da prendere col primo nodo reale.
- Limite: Un turno che riprende un thread (risposta del CEO) deve girare sul nodo dove sta la sua sessione: se quel nodo è caduto, la ripresa fallisce con un errore chiaro.
- Limite: Il lavoro non committato nel worktree di un nodo caduto resta su quel nodo: un requeue su un altro nodo riparte dal ramo di base.
- Limite: Un nodo che «sembra vivo» ma non risponde agli eventi resta assegnatario fino al timeout del turno (durata del turno + 2 minuti).
