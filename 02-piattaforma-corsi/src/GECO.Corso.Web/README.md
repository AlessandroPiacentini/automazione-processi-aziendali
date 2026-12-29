# GECO.Corso.Web

L'applicazione: pagina di vendita, area studenti, pannello di amministrazione, pagamenti.

**Dipende da:** [Domain](../GECO.Corso.Domain/README.md) e [Infrastructure](../GECO.Corso.Infrastructure/README.md).

| Percorso | Contenuto |
|---|---|
| [Program.cs](Program.cs) | Configurazione, limiti di richieste, avvio, comandi di servizio |
| [Endpoints/Endpoints.cs](Endpoints/Endpoints.cs) | Indirizzi per pagamenti, webhook, video, allegati, telemetria |
| [Endpoints/ContenutiEndpoints.cs](Endpoints/ContenutiEndpoints.cs) | Caricamento di video e file dal pannello |
| [Billing/Ordini.cs](Billing/Ordini.cs) | Calcolo di prezzi e sconti, link firmati |
| [Billing/StripeBilling.cs](Billing/StripeBilling.cs) | Creazione delle pagine di pagamento |
| [Billing/StripeWebhookHandler.cs](Billing/StripeWebhookHandler.cs) | Cosa fare a ogni avviso di Stripe |
| [Billing/TentativiRegistro.cs](Billing/TentativiRegistro.cs) | Pagamenti non riusciti |
| [Billing/Fatturazione](Billing/Fatturazione) | Invio delle fatture a un gestionale esterno, spento di default |
| [Services/LessonAccessService.cs](Services/LessonAccessService.cs) | Controllo di accesso a lezioni e file |
| [Services/RateSbloccoService.cs](Services/RateSbloccoService.cs) | Lezioni aperte in base alle rate pagate |
| [Services/CreditoRateService.cs](Services/CreditoRateService.cs) | Rate già versate da scalare nel cambio di piano |
| [Services/SaldoService.cs](Services/SaldoService.cs) | Residuo da saldare |
| [Security](Security) | Intestazioni di sicurezza, primo amministratore, dati demo |
| [Components/Pages](Components/Pages) | Pagine; quelle del pannello sono in `Admin` |

Le pagine degli studenti sono generate dal server come HTML. Quelle del pannello usano Blazor interattivo, cioè si aggiornano senza ricaricare.

Avvio, utenti demo e configurazione: [README del progetto](../../README.md#avvio-in-locale).

Comandi di servizio, da aggiungere all'avvio dell'app:

| Comando | Effetto |
|---|---|
| `--import-lezioni` | Registra nel catalogo le lezioni già caricate |
| `--importa-stripe-falliti [giorni]` | Legge da Stripe lo storico dei pagamenti non riusciti |
| `--importa-test` | Carica le domande dei quiz |
| `--allinea-catalogo [--dry-run]` | Aggiorna la struttura del corso; con `--dry-run` mostra soltanto |
| `--crea-utente <email> "<Nome>" <base\|avanzato\|pro>` | Crea o aggiorna uno studente |
| `--prova-attestato <file.pdf>` | Genera un attestato di esempio |
| `--prova-conversione <file>` | Prova la conversione di un video |
