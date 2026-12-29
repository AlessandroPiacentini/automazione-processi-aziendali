# src

I 16 progetti di Workforce. Le dipendenze vanno verso l'interno: `Abstractions` e `Domain` non conoscono Telegram, SQLite né Claude Code.

| Progetto | Cosa fa |
|---|---|
| [Abstractions](GECO.Omni.Workforce.Abstractions/README.md) | Interfacce e tipi condivisi |
| [Domain](GECO.Omni.Workforce.Domain/README.md) | Regole pure: permessi, hash, oscuramento dei segreti, percorsi |
| [Registry](GECO.Omni.Workforce.Registry/README.md) | Legge e valida i manifest; ciclo di vita degli agenti |
| [Policy](GECO.Omni.Workforce.Policy/README.md) | Decide se un'azione o un messaggio è permesso |
| [Provisioning](GECO.Omni.Workforce.Provisioning/README.md) | Dal manifest genera istruzioni e configurazione dell'agente |
| [Orchestration](GECO.Omni.Workforce.Orchestration/README.md) | Router, esecuzione dei compiti, servizi (assunzioni, sviluppo, invii, quarantena) |
| [Storage.Sqlite](GECO.Omni.Workforce.Storage.Sqlite/README.md) | Bus, approvazioni, budget e compiti su SQLite |
| [Audit.Sqlite](GECO.Omni.Workforce.Audit.Sqlite/README.md) | Registro concatenato con hash |
| [Runtime.ClaudeCode](GECO.Omni.Workforce.Runtime.ClaudeCode/README.md) | Avvia Claude Code e ne legge gli eventi |
| [HookRelay](GECO.Omni.Workforce.HookRelay/README.md) | Programma chiamato prima di ogni strumento |
| [Mcp.Bus](GECO.Omni.Workforce.Mcp.Bus/README.md) | Strumenti con cui l'agente parla al sistema |
| [Gateway.Telegram](GECO.Omni.Workforce.Gateway.Telegram/README.md) | Collegamento con il bot Telegram |
| [Scheduling](GECO.Omni.Workforce.Scheduling/README.md) | Sceglie il nodo per ogni compito |
| [NodeAgent](GECO.Omni.Workforce.NodeAgent/README.md) | Logica del nodo: registrazione, battito, ritiro dei compiti |
| [NodeHost](GECO.Omni.Workforce.NodeHost/README.md) | Programma da installare su un'altra macchina |
| [ControlPlane](GECO.Omni.Workforce.ControlPlane/README.md) | Programma principale: collega tutto e lo avvia |

Eseguibili: `ControlPlane`, `NodeHost`, `HookRelay`, `Mcp.Bus`. Gli ultimi due sono copiati nella cartella `tools/` dei primi due durante la build.
