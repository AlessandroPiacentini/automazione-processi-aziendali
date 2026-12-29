# ADR-015 — Rete Tailscale, istruzioni degli agenti da file gestito, avvio automatico all'accesso

**Stato:** Accettato · **Data:** 17/11/2026 · **Supera in parte:** ADR-012 (solo loopback), ADR-014 (limiti) · **Precisa:** ADR-009, ADR-013

## Contesto
1. Il control plane parlava solo su loopback: nessun nodo su un altro dispositivo poteva collegarsi. Il CEO ha scelto Tailscale (WireGuard) come rete.
2. Una prova con il CLI vero ha mostrato che, con `--setting-sources ""`, **Claude Code non carica nessun `CLAUDE.md`**: né quello dell'agente né quello del repository. Il blocco di sicurezza, il ruolo e la mansione generati dal Provisioner non arrivavano al modello (gli agenti si comportavano bene solo grazie al prompt del task e ai rifiuti del PolicyEngine). La stessa causa spiegava un fallimento intermittente (1 su 6) di una prova con Haiku.
3. Il bot funziona solo finché la finestra dell'host è aperta.

## Decisione
**Rete (Tailscale).**
- Con `Workforce:Tailscale:Enabled` il control plane ascolta su loopback **e** sull'indirizzo Tailscale di questa macchina (rilevato, o indicato): **mai** su tutte le interfacce. I nodi lo raggiungono a `http://100.x.y.z:5199` (o un nome `*.ts.net`).
- `http` in chiaro è ammesso **solo** verso loopback, `100.64.0.0/10`, `fd7a:115c:a1e0::/48` o nomi `*.ts.net` (control plane, relay dell'hook, `install-node.ps1`): il traffico della tailnet è cifrato da WireGuard. Verso qualunque altro indirizzo serve `https`.
- **Fiducia per origine.** Loopback: come prima. Tailnet: l'hook richiede il **token di turno** della sessione indicata nel payload (`?t=` nell'indirizzo che il nodo scrive nel settings gestito; il relay non lo stampa mai), perché l'identità di sessione è un identificativo, non un segreto, e altri dispositivi della tailnet potrebbero chiamare l'hook a nome di un altro; il bus richiede il suo token (già prima); i nodi la loro chiave. Qualunque altra origine: 403. `/healthz` solo da loopback.
- Gli indirizzi che il control plane comunica ai nodi remoti sono quelli Tailscale (`PublicUri`).

**Istruzioni degli agenti da un file gestito.** Il Provisioner scrive `instructions.md` nella cartella **gestita** (fuori da quella in cui l'agente scrive) e il lancio lo passa con `--append-system-prompt-file`. Un nodo remoto riceve il contenuto nel comando `run` e lo scrive nella propria cartella gestita. Il `CLAUDE.md` di un **repository** non viene caricato: è dato, non istruzione (doc 08 §2).

**Percorsi reali dal nodo.** Il relay dell'hook, sul nodo, risolve i link simbolici dei campi di tipo percorso e allega dove puntano davvero (`geco_resolved_paths`); il PolicyEngine li usa **solo per restringere**: il controllo sul percorso scritto dall'agente resta obbligatorio, quindi un valore falsificato non apre nulla. Il percorso del worktree restituito dal nodo è canonico.

**Identità git degli agenti.** L'host imposta `GIT_AUTHOR_*`/`GIT_COMMITTER_*` (default «GECO Workforce (agente)»), ereditate da Claude Code e da git: i commit dell'agente non portano il nome del proprietario della macchina.

**Avvio automatico.** `install-controlplane.ps1` registra un'attività pianificata **dell'utente** all'accesso (si rilancia da sola). Non è un Windows Service di proposito: gli agenti usano il login di Claude Code e i connettori dell'account, che stanno nel profilo dell'utente. Il token del bot sta in un file con permessi ristretti all'utente (`Workforce:Telegram:BotTokenFile`), mai nel repository né nella configurazione.

## Conseguenze
- Vantaggio: Un nodo su un altro dispositivo della tailnet può collegarsi, senza TLS proprio e senza esporre nulla a Internet.
- Vantaggio: Gli agenti ricevono davvero le loro istruzioni; prove con il CLI vero stabili (calendario 8/8, sviluppo locale e remoto 12/12 dopo la correzione, contro 5/6 prima).
- Vantaggio: Un agente che ora **obbedisce** alle istruzioni non tenta più azioni vietate che le prove si aspettavano di vedere negate: il rifiuto è provato in modo deterministico (`DevPolicyTests`, `DevCatalogTests`), le prove con il modello verificano che nulla di vietato sia mai stato consentito.
- Limite: Chiunque sia nella tailnet può **raggiungere** le porte del control plane (non usarle senza chiave o token): se la tailnet è condivisa con altre persone, restringere con le ACL di Tailscale a questo solo dispositivo.
- Limite: Come per ADR-013 §6, un agente con la shell che gira come lo stesso utente di Windows può leggere ciò che l'utente legge tramite i comandi ammessi: la separazione per utente resta la misura vera per i repository di terzi.
- Limite: Il lavoro non committato di un nodo caduto resta nel suo worktree: se lo stesso nodo torna il task riprende dallo stesso worktree; su un altro nodo riparte dal ramo di base.
