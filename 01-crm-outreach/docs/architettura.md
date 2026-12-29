# Architettura

Stati, soglie e regole ricavati dal codice. I valori sono quelli predefiniti.

## Componenti

```mermaid
graph LR
    U[Persona] --> W[Portale e API]
    A[Agente AI] -- MCP --> W
    W --> DB[(SQLite condiviso)]
    K[Worker] --> DB
    K -- SMTP --> P[Provider di posta]
    P -- IMAP --> K
    W -. login .-> O[Server OIDC esterno]
```

Il portale accoda, il worker spedisce. Un solo file SQLite è la fonte di verità per entrambi.
Il codice è diviso in quattro progetti: vedi [src/README.md](../src/README.md).

## Stati di un contatto

```mermaid
stateDiagram-v2
    [*] --> Nuovo
    Nuovo --> Contattato: email inviata
    Contattato --> Risposto: risposta ricevuta
    Risposto --> CallFissata: chiamata fissata
    CallFissata --> CallFissata: rimandata, in corso o assente
    CallFissata --> Vinto: esito vinta
    CallFissata --> Perso: esito persa
```

Il diagramma mostra il percorso tipico. Esistono anche `Accettato` e `NonInTarget`, che si impostano a mano. Una nuova risposta riporta sempre il contatto a `Risposto`, anche da uno stato più avanzato.
I passaggi del diagramma sono metodi di [Contact](../src/GECO.CRM.Domain/Entities/Contact.cs) che scrivono anche una riga nella cronologia. Il cambio di stato a mano invece non lascia traccia.

L'**indirizzo email** ha uno stato separato: `DaReperire`, `Probabile` (dedotto o non verificato), `Consegnata`, `Verificata`, `Bounced` (inesistente), `NonValida`.

## Stati di un invio

```mermaid
stateDiagram-v2
    [*] --> InCoda
    InCoda --> InCoda: bloccato da un limite, si riprova
    InCoda --> Inviata: accettata dal server SMTP
    InCoda --> Fallita: errore definitivo
    InCoda --> Annullata: annullata a mano
```

`Fallita` copre: errore SMTP, contatto disiscritto o senza email, indirizzo non utilizzabile, template mancante.
In modalità di prova l'email resta `InCoda`.

**Contro i doppioni** un invio può avere una chiave unica, garantita da un indice nel database ([SendJobQueue](../src/GECO.CRM.Infrastructure/Repositories/SendJobQueue.cs)):

- da agente: contatto, template e giorno;
- da sequenza: iscrizione e numero del passo.

Gli invii creati dal portale, dalle API o con "riprova" non hanno chiave.

## Un giro di invio

[OutboundMailWorker](../src/GECO.CRM.Worker/Mailing/OutboundMailWorker.cs) parte ogni 5 minuti:

1. Se gli invii sono fermati o il tetto giornaliero è raggiunto, il giro finisce subito.
2. Prende dalla coda al massimo le email che restano nel tetto del giorno.
3. Per ognuna ricontrolla l'arresto generale e quello del verticale, poi disiscrizione e presenza dell'indirizzo.
4. Applica i limiti della tabella sotto.
5. Compila il testo, aggiunge il link di disiscrizione e cerca frasi vietate sul testo finale.
6. In prova scrive nel log. Altrimenti spedisce, salva una copia nella posta inviata e aggiorna il contatto.
7. Aspetta tra 30 e 75 secondi prima della successiva.

Al primo invio il contatto entra nella sequenza attiva del suo verticale, se c'è.

## Controlli prima dell'invio

I codici G sono quelli usati nei commenti e nei messaggi del programma; la numerazione non è continua.
I primi dieci stanno in [GuardrailEvaluator](../src/GECO.CRM.Infrastructure/Guardrails/GuardrailEvaluator.cs), nell'ordine in cui vengono eseguiti.

| Codice | Regola | Valore | Se scatta |
|---|---|---|---|
| G1 | Email al giorno | 25 | Rimanda a domani |
| G16 | Contatto con chiamata fissata, vinto, perso o fuori target; azienda già cliente | - | Resta in coda |
| G7 | Indirizzo da reperire, non valido o già tornato indietro | - | Fallisce |
| G15 | Dominio con troppi bounce definitivi: passano solo indirizzi verificati | più di 2 in 90 giorni | Resta in coda |
| - | Indirizzi solo probabili: serve il permesso nel playbook | 5 al giorno | Rimanda |
| G5 | Orario e giorni | 8-19, ora di Roma, no weekend | Rimanda alla prossima fascia |
| G2 | Email verso lo stesso dominio | 2 in 7 giorni | Rimanda |
| G3 | Persone contattate insieme nella stessa azienda | 2 | Resta in coda |
| G10 | Attesa tra due email allo stesso contatto | 14 giorni | Rimanda |
| G17 | Email totali per contatto | 3 | Resta in coda |
| G11 | Frasi vietate nel testo finale | elenco modificabile | Resta in coda e apre una segnalazione |
| G12 | Richiesta ripetuta con la stessa chiave | - | Non crea un secondo invio |
| G18 | Anomalie rilevate | sezione seguente | Ferma gli invii |

G3 vale solo per i contatti nuovi, così non blocca i solleciti già avviati. G2 conta anche i domini generici come i provider gratuiti.
Le soglie si cambiano nella sezione `Outreach:Worker` ([EmailOptions.cs](../src/GECO.CRM.Worker/Mailing/EmailOptions.cs)); quelle di G15 sono costanti nel codice.

## Arresto degli invii

Si può fermare tutto in tre modi: variabile `CRM_SENDING_DISABLED=true`, interruttore generale, interruttore del singolo verticale ([GuardrailService](../src/GECO.CRM.Infrastructure/Guardrails/GuardrailService.cs)). Le email restano in coda.

Dopo ogni giro [AnomalyDetector](../src/GECO.CRM.Infrastructure/Anomalies/AnomalyDetector.cs) esegue sei controlli:

| Segnale | Soglia | Azione |
|---|---|---|
| Email tornate indietro | oltre il 10% in 24 ore, con almeno 10 invii | Ferma il verticale |
| Risposte negative | 2 in 24 ore | Ferma il verticale |
| Disiscrizioni | 3 in 24 ore | Ferma tutto |
| Errori SMTP | 5 di fila | Ferma tutto |
| Tasso di risposta a 7 giorni | sotto la metà della media a 30 giorni, con almeno 30 invii | Solo segnalazione |
| Costo per risposta a 7 giorni | oltre una volta e mezza il periodo precedente, con almeno 10 risposte | Solo segnalazione |

Ogni arresto apre una segnalazione urgente. **La riattivazione è sempre manuale**, dal portale. Se i dati che hanno causato l'arresto sono ancora nella finestra di 24 ore, il controllo può scattare di nuovo.

## Posta in arrivo

[InboundMailWorker](../src/GECO.CRM.Worker/Mailing/InboundMailWorker.cs) apre la casella in sola lettura e salta i messaggi già visti.

- **Mancata consegna**: codice 5.x = definitiva, l'indirizzo diventa `Bounced`; 4.x = temporanea, viene solo registrata.
- **Risposta automatica** (per esempio "sono in ferie"): registrata, non conta come risposta.
- **Risposta**: il contatto passa a `Risposto` e [ReplyOutcomeClassifier](../src/GECO.CRM.Infrastructure/Mailing/ReplyOutcomeClassifier.cs) assegna un esito cercando parole chiave.

Il classificatore non capisce le negazioni: "non è interessante" risulta positiva. L'esito si corregge a mano.

## Sequenze

[SequenceEngineService](../src/GECO.CRM.Infrastructure/Sequences/SequenceEngineService.cs) gira ogni 30 minuti su un massimo di 100 iscrizioni.

- **Si interrompe** per risposta, disiscrizione, indirizzo inesistente o stato escluso (G16).
- **Aspetta** se gli invii sono fermati o un limite blocca: il passo viene rimandato, mai saltato.
- **Passo email**: accoda l'invio, che ripassa da tutti i controlli. **Passo LinkedIn**: crea un promemoria, nessuna azione automatica.

La sequenza di esempio ha tre passi, con attese di 4 e 11 giorni; con i 14 giorni di G10 i solleciti vengono rimandati. I testi dei solleciti si inseriscono come template.

## Registro delle decisioni AI

Quando un agente sceglie un contatto, un argomento o un messaggio, registra una decisione: tipo, motivazione, fiducia da 0 a 1, esecuzione di appartenenza.

- **Solo aggiunte** ([AgentDecisionRepository](../src/GECO.CRM.Infrastructure/Repositories/AgentDecisionRepository.cs)): una correzione è una nuova decisione che rimanda alla precedente.
- **Catena di hash**: ogni riga contiene un'impronta SHA-256 calcolata anche sulla precedente. Una verifica trova le righe alterate.
- **Previsioni**: l'agente può stimare un risultato; ogni 6 ore il worker lo confronta con i fatti. La calibrazione dice se una fiducia dell'80% corrisponde davvero a 8 casi su 10.

Limiti: la catena non è firmata, quindi chi può riscrivere tutto il database può ricalcolarla. Alcuni campi, tra cui esito, modello e versione del prompt, non entrano nell'impronta.
