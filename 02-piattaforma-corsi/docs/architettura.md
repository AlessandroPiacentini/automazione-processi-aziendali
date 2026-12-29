# Architettura

## Componenti

Un'unica applicazione .NET 10, un database SQLite, una cartella per i video. Dipendenze fra i progetti: [src/README.md](../src/README.md).

```mermaid
graph LR
    B["Browser"] --> P["Caddy, HTTPS"]
    P --> W["GECO.Corso.Web"]
    ST["Stripe"] -->|"webhook"| P
    W -->|"crea i pagamenti"| ST
    W --> DB[("SQLite")]
    W --> FS["Video e allegati"]
    W --> M["Server di posta"]
    W -.->|"facoltativo"| G["Gestionale fatture"]
    PC["Strumento Import"] -.->|"ssh"| FS
```

- **Caddy** riceve il traffico e gestisce HTTPS. Il contenitore dell'app non pubblica porte: vedi [compose.yaml](../deploy/compose.yaml).
- **Area studenti**: pagine HTML generate dal server. **Pannello**: Blazor interattivo.
- **Lavori in background**: conversione dei video, uno alla volta, e invio delle fatture se abilitato.
- **Servizi facoltativi**: senza chiavi Stripe o server di posta l'app parte lo stesso, con quelle funzioni spente.

## Modello dati

Definito in [CorsoDbContext.cs](../src/GECO.Corso.Infrastructure/Persistence/CorsoDbContext.cs). Lo schema mostra i legami principali.

```mermaid
erDiagram
    Modulo ||--o{ Lezione : contiene
    Lezione ||--o{ Allegato : ha
    Lezione ||--o{ DomandaTest : ha
    Studente ||--o{ Avanzamento : registra
    Lezione ||--o{ Avanzamento : riguarda
    Studente ||--o{ AccessoModulo : riceve
    Modulo ||--o{ AccessoModulo : concede
    Studente |o--o{ Pagamento : effettua
    Studente |o--o{ Abbonamento : paga
    Studente ||--o{ ProvaTest : svolge
    Studente ||--o{ Attestato : ottiene
    Studente ||--o{ SessioneVideo : guarda
```

| Gruppo | Tabelle | Note |
|---|---|---|
| Catalogo | Modulo, Lezione, Allegato, Lavorazione | Ogni lezione ha un piano minimo. Lavorazione è la coda di conversione |
| Persone | Studente, AccessoModulo, Avanzamento | Più le tabelle di ASP.NET Identity |
| Pagamenti | Pagamento, Abbonamento, TentativoPagamento, StripeEvento | StripeEvento contiene gli avvisi già elaborati |
| Verifica | DomandaTest, ProvaTest, Attestato | Un attestato per studente e piano |
| Analisi | Evento, SessioneVideo, VisioneBin, SaltoBin, ContatoreGiornaliero | I contatori sono totali per giorno, senza identità |

I piani sono in ordine: Starter, Base, Avanzato, Pro. Ognuno comprende le lezioni dei precedenti.

Alcuni vincoli di unicità impediscono i doppioni anche in caso di errore nel codice: sessione di pagamento, abbonamento, riferimento del tentativo fallito, codice dell'attestato.

## Il webhook, passo per passo

Il webhook è la chiamata con cui Stripe avvisa il server che è successo qualcosa. L'accesso dipende da questa chiamata, non dal ritorno del cliente sul sito: chi chiude la pagina dopo aver pagato riceve comunque l'account.

```mermaid
sequenceDiagram
    participant S as Stripe
    participant E as Endpoint
    participant H as StripeWebhookHandler
    participant D as Database
    participant M as Email
    S->>E: POST /stripe/webhook
    E->>H: contenuto e firma
    H->>H: verifica della firma
    Note over E,H: firma non valida: risposta 400
    H->>H: attende il proprio turno
    H->>D: evento già elaborato?
    Note over H,D: se sì: risposta 200, nessun effetto
    H->>D: apre la transazione
    H->>D: pagamento, account o piano
    Note over H,D: evento non pertinente: annulla e risponde 200
    H->>D: salva l'evento e conferma
    H->>M: invito, conferma, avvisi
    H-->>E: elaborato
    E-->>S: 200
```

1. **Pagamenti spenti**: l'endpoint risponde 404.
2. **Firma**: verificata con la libreria di Stripe. Un messaggio alterato o vecchio riceve 400.
3. **Turno**: un avviso alla volta, con un semaforo in memoria. Vale perché l'app gira in un solo processo.
4. **Duplicati**: se l'identificativo è già in `StripeEvento` la risposta è 200, senza effetti.
5. **Transazione**: si applicano le modifiche. Gli eventi di altre applicazioni sullo stesso account Stripe si ignorano, grazie all'etichetta `app=corso`.
6. **Conferma**: l'identificativo si salva nella stessa transazione delle modifiche.
7. **Email**: partono dopo la conferma. Un errore di invio finisce nel registro tecnico e non annulla il pagamento.

Se qualcosa fallisce prima del punto 7, la transazione non viene confermata e la risposta è un errore: Stripe rimanda l'avviso più tardi. Alcuni passaggi chiamano Stripe durante la transazione (fine programmata delle rate, annullamento dell'abbonamento): sono fatti per poter essere ripetuti.

### Cosa succede per ogni evento

| Evento Stripe | Effetto |
|---|---|
| `checkout.session.completed` pagato, `checkout.session.async_payment_succeeded` | Account nuovo con invito, oppure piano superiore. Per la sola consulenza nessun account |
| `checkout.session.completed` non ancora pagato | Registrato in attesa, nessun accesso |
| `checkout.session.async_payment_failed` | Pagamento segnato come fallito |
| `checkout.session.expired`, `payment_intent.payment_failed` | Registrato fra i tentativi non riusciti |
| `invoice.paid` | Rata registrata; accesso riattivato se era sospeso per la rata |
| `invoice.payment_failed` | Accesso sospeso, email al cliente e all'amministratore |
| `customer.subscription.deleted`, `customer.subscription.updated` con stato `unpaid` | Se le rate non erano finite: piano interrotto e accesso sospeso |
| `charge.refunded`, `charge.dispute.created` | Segnato «da rivedere»: decide una persona |

I casi ambigui, come un pagamento per un piano che lo studente ha già, si segnano «da rivedere» invece di essere risolti da soli.

Codice: [StripeWebhookHandler.cs](../src/GECO.Corso.Web/Billing/StripeWebhookHandler.cs). Test: [StripeWebhookTests.cs](../tests/GECO.Corso.IntegrationTests/Billing/StripeWebhookTests.cs).

## Link ordine firmati

L'amministratore compila l'offerta e il server genera `/ordine/{token}`. Il token contiene i dati dell'offerta e una firma HMAC-SHA256. Alla visita:

1. il server ricalcola la firma e la confronta in tempo costante, così i tempi di risposta non danno indizi;
2. controlla la scadenza;
3. calcola il prezzo dal listino corrente e applica lo sconto;
4. crea una nuova pagina di pagamento Stripe.

I dati nel token sono firmati, non cifrati: chi ha il link può leggerli, compresa la nota interna, ma non cambiarli. Per il saldo delle rate l'importo si ricalcola dai pagamenti registrati. Codice: [Ordini.cs](../src/GECO.Corso.Web/Billing/Ordini.cs).

## Rate e accesso

- Le rate sono un abbonamento mensile Stripe con una fine programmata.
- Una rata non pagata sospende subito. Le sessioni già aperte si chiudono al controllo successivo, entro circa un minuto.
- La sospensione per rata è distinta da quella manuale: un pagamento non riapre un account chiuso dall'amministratore.
- Con lo sblocco progressivo le lezioni aperte sono in proporzione al pagato, arrotondate per eccesso. Introduzione e webinar restano sempre aperti.

## Sicurezza

### Accessi

- Ogni pagina richiede il login, salvo quelle dichiarate pubbliche. Il pannello richiede il ruolo Admin.
- [LessonAccessService.cs](../src/GECO.Corso.Web/Services/LessonAccessService.cs) decide per lezioni, video, allegati e immagini. Legge stato e piano dal database, non dal cookie, con una memoria di 30 secondi che si svuota quando cambiano.
- Dopo 5 password errate l'account si blocca per 15 minuti.
- L'invito vale 7 giorni e una volta sola. Il link per reimpostare la password vale 2 ore, e la risposta è la stessa anche se l'email non esiste.

### Token video

L'indirizzo di un video contiene un token firmato con studente, lezione e scadenza (5 ore). A ogni file richiesto il server controlla:

1. firma e scadenza;
2. che l'utente collegato sia quello del token;
3. che abbia ancora accesso alla lezione;
4. che il nome del file sia fra quelli ammessi e resti nella cartella della lezione.

Un link copiato non funziona quindi con un altro account. Non è un sistema anticopia: chi ha accesso può comunque registrare lo schermo. Codice: [VideoTokenService.cs](../src/GECO.Corso.Infrastructure/Video/VideoTokenService.cs), [VideoPathGuard.cs](../src/GECO.Corso.Infrastructure/Video/VideoPathGuard.cs).

### Limiti di richieste

Per indirizzo IP, definiti in [Program.cs](../src/GECO.Corso.Web/Program.cs). Oltre il limite la risposta è 429.

| Richiesta | Limite |
|---|---|
| Login | 10 al minuto, configurabile |
| Password dimenticata, reimpostazione | 5 ogni 15 minuti ciascuna |
| Accettazione dell'invito | 10 ogni 15 minuti |
| Apertura di un pagamento (`/acquista/…`, `/passa-a/…`, `/ordine/…`) | 12 ogni 5 minuti in totale |
| Telemetria video | 240 al minuto |

### Altre protezioni

- Chiavi Stripe reali rifiutate finché non si abilitano in modo esplicito.
- Fuori dallo sviluppo l'app non parte se la chiave dei token manca o è troppo corta.
- Cookie non leggibile dagli script e solo su HTTPS; protezione dai moduli inviati da altri siti; regole del browser che bloccano gli script in linea.
- Esportazioni CSV protette dalle formule inserite nei nomi.
- Il contenitore gira con un utente senza privilegi di amministratore.

## Limiti dell'architettura

- **Un solo processo.** Turno dei webhook, memoria degli accessi e coda di conversione presuppongono un solo server. Per averne di più servirebbero un database server e un blocco condiviso.
- **Email senza ripetizione.** Se l'invio fallisce dopo la conferma non c'è una coda che riprova.
- **Nessun sollecito automatico** per pagamenti rifiutati o abbandonati.
- **Statistiche aggregate.** Il percorso di un singolo visitatore, dalla visita all'acquisto, non si può ricostruire.
