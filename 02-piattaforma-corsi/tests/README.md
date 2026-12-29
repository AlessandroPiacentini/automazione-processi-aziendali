# Test

544 test di integrazione e 246 unitari. I numeri contano i casi eseguiti: uno stesso metodo può girare con più dati.

```bash
dotnet test GECO.Corso.slnx
```

Il comando va lanciato dalla radice del progetto. Non servono chiavi né `ffmpeg`. La rete serve solo la prima volta, per scaricare i pacchetti.

## Unitari: `GECO.Corso.UnitTests`

Verificano una regola alla volta, senza server né database: accesso per piano, lezioni aperte a rate, token video e percorsi vietati, lettura delle domande, conversione e caricamento.

## Integrazione: `GECO.Corso.IntegrationTests`

La maggior parte avvia l'applicazione vera in memoria e la usa con richieste HTTP, come farebbe un browser. Alcuni verificano direttamente un servizio o un calcolo.

| Cartella | Cosa verifica |
|---|---|
| [Access](GECO.Corso.IntegrationTests/Access) | Accesso di ogni tipo di utente a pagine, video e allegati; login, inviti, password |
| [Billing](GECO.Corso.IntegrationTests/Billing) | Prezzi, link firmati, webhook, rate, sospensioni, saldo, pagamenti falliti, fatture |
| [Analisi](GECO.Corso.IntegrationTests/Analisi) | Raccolta dei dati di visione e calcolo delle statistiche |
| [Content](GECO.Corso.IntegrationTests/Content) | Moduli, lezioni, caricamenti, conversione, copertine |
| [Persistence](GECO.Corso.IntegrationTests/Persistence) | Catalogo iniziale e aggiornamento di un database esistente |

Nella cartella principale ci sono anche i test sui moduli concessi singolarmente e su quiz e attestati.

L'ambiente è in [CorsoWebApplicationFactory.cs](GECO.Corso.IntegrationTests/Infrastructure/CorsoWebApplicationFactory.cs):

- database SQLite in memoria, creato con le stesse migrazioni dell'app;
- orologio controllato dal test, per simulare scadenze;
- email catturate e non spedite;
- Stripe e `ffmpeg` simulati; i webhook hanno una firma valida, calcolata come fa Stripe;
- chiavi e password presenti nei test sono valori finti.

Casi utili da leggere:

- [StripeWebhookTests.cs](GECO.Corso.IntegrationTests/Billing/StripeWebhookTests.cs): firma falsa, avvisi doppi, rimborsi.
- [SospensioneESaldoTests.cs](GECO.Corso.IntegrationTests/Billing/SospensioneESaldoTests.cs): rata non pagata, riattivazione, saldo.
- [AccessMatrixTests.cs](GECO.Corso.IntegrationTests/Access/AccessMatrixTests.cs): risultati attesi scritti a mano, non calcolati con la regola che si vuole verificare.

## Cosa non coprono

Non c'è un test automatico contro il vero Stripe, né un test in un browser reale. I 15 minuti di blocco dopo troppi accessi errati non sono simulati, perché dipendono dall'orologio interno di Identity.
