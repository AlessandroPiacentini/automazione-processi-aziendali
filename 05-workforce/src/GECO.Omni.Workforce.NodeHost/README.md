# Workforce.NodeHost

Il programma da installare su un'altra macchina perché ospiti agenti. Sul nodo gira solo Claude Code: decisioni, budget e registro restano sul control plane.

- [NodeCommandExecutor.cs](NodeCommandExecutor.cs): esegue i comandi ricevuti e ne verifica indirizzi, identificativi e cartelle.
- [NodeHostOptions.cs](NodeHostOptions.cs): configurazione (`Node:...`).
- [install-node.ps1](install-node.ps1) per Windows, [geco-node.service](geco-node.service) per Linux con systemd.

Provato nei test con processi veri sulla stessa macchina, non ancora su dispositivi reali distinti. Dettagli in [ADR-014](../../docs/workforce/adr/ADR-014-esecuzione-su-nodi-remoti.md).
