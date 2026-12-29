# Piattaforma corsi: vendita, accesso e analisi

Applicazione web che vende un corso online e lo eroga: pagamento, creazione dell'account, lezioni video, passaggio a un piano superiore, statistiche.

## Il problema aziendale

Chi vende un corso o un servizio a più livelli di prezzo di solito fa a mano una serie di passaggi: manda il link di pagamento, controlla l'incasso, crea l'utente, sospende chi non paga una rata, propone il livello successivo. Ogni passaggio manuale è un ritardo o una dimenticanza possibile.

Qui i passaggi sono collegati:

- il pagamento confermato crea l'account o alza il piano, senza intervento;
- chi vende prepara in pochi campi un'offerta personale (sconto, rate, ore di consulenza) e ottiene un link non modificabile;
- una rata non pagata sospende l'accesso, una rata pagata lo riapre;
- carte rifiutate e pagamenti lasciati a metà finiscono in un elenco da ricontattare;
- visite, clic e acquisti si leggono in un'unica pagina.

## Il flusso

Le entrate sono due: la pagina di vendita pubblica e il link personale preparato dall'amministratore. Portano entrambe al Checkout, cioè la pagina di pagamento ospitata da Stripe.

```mermaid
graph TD
    V["Visita alla pagina di vendita, /acquista"] --> C["Scelta del piano, /acquista/{piano}"]
    A["L'amministratore prepara un'offerta, /admin/pagamenti"] --> L["Link ordine firmato, /ordine/{token}"]
    C --> S["Stripe Checkout"]
    L --> S
    S -->|"pagato"| W["Webhook: Stripe avvisa il server, /stripe/webhook"]
    S -->|"scaduto o carta rifiutata"| T["Elenco dei tentativi falliti, per l'amministratore"]
    T -->|"nuovo link, inviato a mano"| L
    W -->|"cliente nuovo"| I["Account e invito via email"]
    W -->|"cliente con piano inferiore"| P["Piano aggiornato"]
    W -->|"solo consulenza"| K["Conferma via email, nessun account"]
    I --> E["Accesso alle lezioni del piano"]
    P --> E
    E --> U["Proposta del piano superiore, /piano"]
    U -->|"paga la differenza: /passa-a/{piano}"| S
    V -.-> N["Analisi della vendita, /admin/analisi"]
    C -.-> N
    W -.-> N
    U -.-> N
```

Il dettaglio tecnico è in [docs/architettura.md](docs/architettura.md).

## Funzioni principali

**Vendita**
- Pagina pubblica con i piani e il confronto delle lezioni incluse, contate dal catalogo.
- Link personali con sconto in euro, rate mensili (da 2 a 24), anticipo, ore di consulenza, scadenza.
- Passaggio di piano pagando solo la differenza. A chi paga a rate si scala quanto ha già versato.
- Saldo anticipato delle rate, online o registrato come bonifico.

**Amministrazione**
- Studenti, inviti, sospensioni, singoli moduli concessi senza acquistare un piano.
- Pagamenti, tentativi non riusciti con il motivo in italiano, esportazione CSV per la contabilità.
- Lezioni, video, allegati e copertine caricati dal pannello.
- Invio delle fatture a un gestionale esterno, spento di default.

**Studio**
- Lettore video con ripresa dal punto lasciato, allegati, avanzamento.
- Quiz corretti sul server e attestato PDF con pagina pubblica di verifica.

**Analisi**
- Visite, clic, acquisti, inviti al piano superiore visti e cliccati, su 7, 30 o 90 giorni.
- Per ogni lezione: quali parti vengono riviste, saltate o abbandonate.
- Indicazioni automatiche in parole, per esempio studenti fermi da una settimana.

## Scelte tecniche da guardare

| Scelta | Perché | Dove |
|---|---|---|
| Link ordine firmati (HMAC, un sigillo calcolato con una chiave segreta) | Il cliente non può cambiare sconto, rate o scadenza. Il prezzo di listino lo mette il server | [Ordini.cs](src/GECO.Corso.Web/Billing/Ordini.cs) |
| Ogni avviso di Stripe elaborato una volta sola | Stripe può mandare due volte lo stesso avviso: l'identificativo è salvato e il duplicato non ha effetti | [StripeWebhookHandler.cs](src/GECO.Corso.Web/Billing/StripeWebhookHandler.cs) |
| Una sola transazione per pagamento, account e avviso | O si salva tutto o niente. In caso di errore Stripe riprova | [StripeWebhookHandler.cs](src/GECO.Corso.Web/Billing/StripeWebhookHandler.cs) |
| Email solo dopo il salvataggio | Nessun invito per un'operazione annullata, nessun doppione quando Stripe riprova | [StripeWebhookHandler.cs](src/GECO.Corso.Web/Billing/StripeWebhookHandler.cs) |
| Sospensione e riattivazione legate alla rata | L'accesso segue i pagamenti; una sospensione decisa a mano resta distinta | [StripeWebhookHandler.cs](src/GECO.Corso.Web/Billing/StripeWebhookHandler.cs) |
| Lezioni sbloccate in proporzione al pagato | Conta quanto è stato versato, non il calendario | [RateSbloccoService.cs](src/GECO.Corso.Web/Services/RateSbloccoService.cs), [AccessPolicy.cs](src/GECO.Corso.Domain/AccessPolicy.cs) |
| Registro dei pagamenti falliti | Ogni tentativo si registra una volta e si chiude da solo se il cliente poi paga | [TentativiRegistro.cs](src/GECO.Corso.Web/Billing/TentativiRegistro.cs) |
| Analisi della vendita con contatori giornalieri | Le visite pubbliche si contano senza identificare chi visita | [AnalisiService.cs](src/GECO.Corso.Infrastructure/Services/AnalisiService.cs), [AnalisiMiddleware.cs](src/GECO.Corso.Web/Security/AnalisiMiddleware.cs) |

Tecnologie: .NET 10, Blazor Server, EF Core con SQLite, Stripe.net, Docker.

## Struttura

```text
src/      quattro progetti .NET: regole, dati e servizi, sito web, strumento per i video
tests/    test unitari e di integrazione
docs/     architettura
deploy/   Docker Compose ed elenco delle variabili d'ambiente
```

Guide: [src](src/README.md), [tests](tests/README.md), [architettura](docs/architettura.md).

## Avvio in locale

Serve l'SDK .NET 10. I passaggi sono ricavati dalla lettura di [Program.cs](src/GECO.Corso.Web/Program.cs), [launchSettings.json](src/GECO.Corso.Web/Properties/launchSettings.json) e [DevSeed.cs](src/GECO.Corso.Web/Security/DevSeed.cs).

```bash
dotnet dev-certs https --trust
dotnet run --project src/GECO.Corso.Web --launch-profile https -- --Dev:SeedDemo=true
```

Il sito risponde su `https://localhost:7047`. Il profilo HTTPS è quello consigliato perché il cookie di accesso è marcato come «solo connessione sicura».

All'avvio l'app crea il database SQLite e il catalogo del corso. `Dev:SeedDemo=true` vale solo in ambiente Development e aggiunge tre utenti:

| Utente | Ruolo |
|---|---|
| `admin@demo.test` | amministratore |
| `base@demo.test` | studente, piano Base |
| `avanzato@demo.test` | studente, piano Avanzato |

La password comune è la costante `PasswordDemo` in [DevSeed.cs](src/GECO.Corso.Web/Security/DevSeed.cs).

I quiz non si caricano da soli: `dotnet run --project src/GECO.Corso.Web --launch-profile https -- --importa-test` li aggiunge ed esce.

Non servono altre configurazioni. Senza chiavi Stripe i pagamenti sono spenti e i prezzi letti da Stripe appaiono come «Su richiesta». Senza server di posta le email non partono. `ffmpeg` serve solo per caricare video. Per provare i pagamenti servono chiavi Stripe di test: i nomi delle variabili sono in [deploy/.env.example](deploy/.env.example).

## Test

544 test di integrazione e 246 unitari.

```bash
dotnet test GECO.Corso.slnx
```

Stripe, email e conversione video sono simulati: non servono chiavi. Dettagli in [tests/README.md](tests/README.md).

## Limiti noti

- **Nessun sollecito automatico** per carte rifiutate e pagamenti abbandonati: l'amministratore li vede, prepara un nuovo link e lo invia a mano. Gli avvisi automatici al cliente riguardano solo le rate: rata non pagata, piano interrotto, accesso riattivato.
- L'analisi della vendita usa totali giornalieri: non segue il singolo visitatore e non distingue la provenienza (campagna, social, ricerca).
- Nella stessa analisi ogni rata pagata conta come un pagamento. Il piano Starter e le aperture dei link personali non hanno una voce propria.
- Un solo server: il database è SQLite e il blocco che fa elaborare un avviso di Stripe alla volta vale per un solo processo.
- Se un'email non parte dopo un pagamento, l'errore resta nel registro tecnico e non c'è un nuovo tentativo. L'invito si può rimandare dal pannello.
- I video sono protetti da link personali a scadenza, non da un sistema anticopia (DRM).
