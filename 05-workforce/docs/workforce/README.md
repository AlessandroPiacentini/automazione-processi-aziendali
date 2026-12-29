# Documentazione di Workforce

Per iniziare: [16, Il sistema com'è fatto](16-sistema-come-e-fatto.md).

| Documento | Argomento |
|---|---|
| [03](03-architettura.md) | Architettura e componenti |
| [04](04-modello-organizzativo.md) | Livelli, gerarchia e regole ORG |
| [05](05-manifest-agenti.md) | Manifest, generazione dell'agente, ciclo di vita, assunzioni |
| [06](06-nodi-e-scheduler.md) | Nodi, scelta della macchina, code |
| [07](07-bus-e-protocollo.md) | Messaggi, strumenti `geco-bus`, instradamento, Telegram |
| [08](08-sicurezza.md) | Minacce, quarantena, hook, segreti |
| [09](09-audit-e-osservabilita.md) | Registro, tracce, riepiloghi |
| [10](10-consumi-e-budget.md) | Consumo di token e tetti |
| [11](11-self-improvement.md) | Miglioramento controllato |
| [12](12-reparti-clienti.md) | Reparti di sviluppo |
| [16](16-sistema-come-e-fatto.md) | Panoramica del sistema realizzato |

- [adr/](adr/README.md): decisioni di architettura, con motivi e alternative scartate.
- [schemas/](schemas): formato di [agenti](schemas/agent.schema.json), [nodi](schemas/node.schema.json) e [messaggi](schemas/message.schema.json).
- [examples/](examples): manifest del disegno iniziale, validi per lo schema ma non usati. Quelli reali sono in [workforce/](../../workforce/README.md).

La numerazione non è continua: i commenti nel codice citano i documenti per numero.
Nei commenti del codice le sigle `FR-`, `NFR-` e `D-` seguite da un numero sono requisiti e decisioni di quei documenti.

Dove una funzione era prevista ma non esiste, il testo dice «non realizzato». Gli ADR riportano la decisione alla loro data; se è stata superata, lo indica una nota.

## Termini

- **CEO**: la persona che comanda il sistema e approva.
- **Control plane**: il programma centrale che decide, coordina e registra.
- **Tenant**: uno spazio separato, con dati e budget propri.
- **Capability**: un permesso astratto, per esempio `calendar.delete`.
- **Hook**: programma che Claude Code esegue prima di usare uno strumento.
- **Worktree**: copia di lavoro di un repository git, separata da quella principale.
- **MCP**: protocollo con cui un modello usa strumenti esterni.
