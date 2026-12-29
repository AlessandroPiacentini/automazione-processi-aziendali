# Codice sorgente

Quattro progetti .NET 10. Le regole di base stanno in fondo alla catena e non conoscono né il database né il sito.

```mermaid
graph BT
    Import["GECO.Corso.Import, conversione e caricamento video"] --> Domain["GECO.Corso.Domain, entità e regole"]
    Infrastructure["GECO.Corso.Infrastructure, database, email, contenuti, analisi"] --> Domain
    Infrastructure --> Import
    Web["GECO.Corso.Web, sito, pannello, pagamenti"] --> Domain
    Web --> Infrastructure
```

La freccia significa «dipende da».

| Progetto | Tipo | Contenuto |
|---|---|---|
| [GECO.Corso.Domain](GECO.Corso.Domain/README.md) | libreria | Studenti, piani, lezioni, pagamenti, regola di accesso |
| [GECO.Corso.Infrastructure](GECO.Corso.Infrastructure/README.md) | libreria | Database, inviti, email, contenuti, token video, statistiche |
| [GECO.Corso.Web](GECO.Corso.Web/README.md) | applicazione web | Pagine, pannello di amministrazione, Stripe, fatturazione |
| [GECO.Corso.Import](GECO.Corso.Import/README.md) | riga di comando | Converte le lezioni sul PC e le carica sul server |

`Infrastructure` dipende da `Import` perché il pannello web riusa le stesse regole di conversione dello strumento da PC: un video dà lo stesso formato qualunque strada prenda.

Da dove iniziare a leggere:

1. [AccessPolicy.cs](GECO.Corso.Domain/AccessPolicy.cs): chi può vedere cosa.
2. [Ordini.cs](GECO.Corso.Web/Billing/Ordini.cs): prezzi, sconti e link firmati.
3. [StripeWebhookHandler.cs](GECO.Corso.Web/Billing/StripeWebhookHandler.cs): cosa succede dopo un pagamento.
4. [LessonAccessService.cs](GECO.Corso.Web/Services/LessonAccessService.cs): il controllo prima di ogni pagina e file.
