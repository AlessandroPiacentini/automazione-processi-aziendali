# ADR-012 — Protocollo fra control plane e Node Agent: HTTP in pull con chiave per nodo; gRPC e mTLS quando c'è un secondo nodo vero

**Aggiornamento (ADR-015):** «solo loopback» è superato: ora anche la rete Tailscale, con le regole di fiducia per origine descritte lì.

**Stato:** Accettato · **Data:** 17/11/2026 · **Precisa:** ADR-004, ADR-010, doc 06 §3

## Contesto
Il doc 06 prevede un Node Agent che apre uno stream gRPC con mTLS verso il control plane. Oggi esiste un solo host e nessun VPS; il control plane ascolta solo su loopback (ADR-010). Serve un protocollo che funzioni adesso, sia testabile end-to-end e non vada buttato quando i nodi saranno due.

## Decisione
- **Il nodo chiama il control plane, mai il contrario** (pull): nessuna porta aperta sul nodo, funziona dietro NAT. Endpoint `POST /nodes/{id}/register | heartbeat | poll | tasks/{taskId}/started | checkpoint | finished` (contratto in `Abstractions/NodeProtocol.cs`). La `poll` è long-poll (fino a 25 s).
- **Autenticazione per nodo.** Ogni nodo ha una chiave a 256 bit generata da `NodeKeyStore.Enroll`, mostrata una sola volta; il control plane conserva solo l'hash (SHA-256), confronto a tempo costante. La chiave di un nodo non vale per un altro; si revoca togliendo il file. Un nodo che non è nei manifest in git non si registra comunque (`NodeRegistry.Register`).
- **Un nodo può toccare solo i propri task**: ogni chiamata su un task verifica che sia assegnato a quel nodo.
- **Niente esecuzione doppia**: l'heartbeat dichiara i task in corso e la risposta elenca quelli che il control plane non considera più del nodo (requeue, annullamento); il nodo li interrompe. Un `finished` tardivo su un task non più suo è rifiutato (409).
- **Solo loopback per ora**: gli endpoint sono sullo stesso listener di hook e bus e rispondono 403 a chi non è locale. Esporli in rete richiede TLS: è la decisione che si prende con il primo nodo remoto (mTLS o rete privata Tailscale), non prima.

## Alternative scartate
- gRPC subito: costo (pacchetti, HTTP/2, certificati) senza beneficio con un solo host; il contratto HTTP resta lo stesso, cambierebbe il trasporto.
- Push dal control plane al nodo: richiede una porta aperta sul nodo e un indirizzo raggiungibile.
- Segreto condiviso unico per tutti i nodi: un nodo compromesso potrebbe farsi passare per un altro.

## Conseguenze
- Vantaggio: Il percorso nodo → scheduler → esecuzione è testabile end-to-end con HTTP vero.
- Vantaggio: Nessuna credenziale in chiaro sul control plane.
- Limite: Finché è solo loopback, un nodo su un'altra macchina non può collegarsi: è voluto, ed è il primo passo da fare con il VPS.
- Limite: La long-poll mantiene una connessione aperta per nodo (irrilevante a questa scala).
