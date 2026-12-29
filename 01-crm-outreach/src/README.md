# Codice sorgente

Quattro progetti. Le dipendenze vanno in una sola direzione: le regole non sanno nulla di database, web o posta.

```mermaid
graph LR
    Web[Web, portale, API, MCP] --> Infra[Infrastructure, dati e servizi]
    Worker[Worker, posta e lavori periodici] --> Infra
    Web --> Domain[Domain, regole]
    Worker --> Domain
    Infra --> Domain
```

| Progetto | Contenuto |
|---|---|
| [GECO.CRM.Domain](GECO.CRM.Domain/README.md) | Contatti, aziende, invii, sequenze, decisioni AI e le loro regole |
| [GECO.CRM.Infrastructure](GECO.CRM.Infrastructure/README.md) | Database, controlli prima dell'invio, anomalie, sequenze, verifica email |
| [GECO.CRM.Web](GECO.CRM.Web/README.md) | Portale Blazor, API REST, strumenti MCP, comandi di manutenzione |
| [GECO.CRM.Worker](GECO.CRM.Worker/README.md) | Processo in background che spedisce, legge la posta e avanza le sequenze |

Portale e worker non si parlano direttamente: condividono lo stesso database SQLite.
Il portale mette un'email in coda, il worker la trova al giro successivo.
