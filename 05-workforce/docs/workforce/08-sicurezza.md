# 08 — Sicurezza

## 1. Minacce considerate
| ID | Minaccia | Contromisure presenti |
|---|---|---|
| T1 | Un testo esterno contiene istruzioni per l'agente | Quarantena (§2), minimo privilegio, approvazioni |
| T2 | Istruzioni nascoste in una pagina web | Gli agenti non hanno strumenti web: non sono nel catalogo, quindi sono negati |
| T3 | Un'istruzione ostile diventa una regola permanente | Le lezioni nascono solo dalle correzioni del CEO e dal registro (§6) |
| T4 | Un agente ottiene da un altro ciò che non può fare | ORG-1, ORG-2 e ORG-4; il marchio di dato esterno si propaga |
| T5 | Un agente si finge un altro | Identità e tenant dalla sessione o dal token di turno |
| T6 | Dati inviati fuori | Invii eseguiti dal codice dopo approvazione, destinatari da elenco, controllo di link e segreti |
| T7 | Dati di un tenant visti da un altro | Dati separati per tenant; reparti cliente rifiutati (§5) |
| T8 | Un nodo compromesso | Chiave per nodo, revocabile; può agire solo sui compiti assegnati a lui |
| T9 | Consumo fuori controllo | Tetto di token, limite di turni e di durata |
| T10 | Azioni distruttive | Comandi di shell da un elenco ammesso; capacità critiche sempre con approvazione |

## 2. Quarantena
Il testo scritto da estranei non arriva mai intero a un agente.

1. Lo legge un modello piccolo (Haiku) **senza strumenti** e senza memoria della sessione.
2. Il modello può solo riempire uno **schema chiuso**. Se l'uscita non è valida si riprova una volta; poi il contenuto è scartato, con un avviso di sicurezza.
3. Il codice **ricostruisce** il risultato campo per campo e ripulisce le stringhe.
4. In parallelo il codice cerca nel testo originale frasi che danno istruzioni a un'AI. Se le trova aggiunge un segnale, omette la citazione e registra l'evento.
5. L'agente riceve i campi e una citazione di al massimo 200 caratteri, marcati come dato esterno.

Il rilevatore del punto 4 è un aiuto, non una garanzia. La garanzia è che chi legge il testo non può agire, e chi agisce ha bisogno di un'approvazione.
Codice: [Quarantine.cs](../../src/GECO.Omni.Workforce.Orchestration/Quarantine.cs). Decisione: [ADR-018](adr/ADR-018-quarantena-collector-e-azioni-in-uscita-imposte-dal-codice.md).

Un caso resta fuori dalla quarantena: il calendario, che può contenere testo scritto da chi manda un invito. Dopo averlo letto la sessione è marcata come esterna e le azioni ad alto rischio chiedono approvazione.

## 3. Permessi e hook
Prima di ogni strumento Claude Code esegue un **hook**, che interroga il PolicyEngine. Il PolicyEngine nega se:
- il sistema è in pausa o l'agente non è in servizio;
- lo strumento, con quegli argomenti, non corrisponde a nessuna capacità del catalogo;
- il budget del giorno è finito;
- il manifest non consente la capacità;
- serve un'approvazione e non ce n'è una valida per quegli argomenti.

Vincoli verificati con il CLI 2.1.325 e riportati in [ADR-009](adr/ADR-009-enforcement-hook-e-configurazione-gestita.md):
- l'hook è un comando, non una chiamata HTTP diretta: quella lascerebbe passare lo strumento se il sistema non risponde;
- anche un hook scaduto lascerebbe passare, quindi il comando ha un limite di tempo più corto (`timeout 9 ... || exit 2`);
- la configurazione è fuori dalla cartella dell'agente, che così non può spegnere i propri hook;
- l'hook non risponde mai «consenti»: restano validi anche i permessi statici di Claude Code;
- si caricano solo gli strumenti presenti nel manifest.

Non c'è un hook dopo l'esecuzione. Il registro contiene la decisione presa prima dell'azione, non il risultato dello strumento.

## 4. Blocco di sicurezza nelle istruzioni
Ogni agente riceve in testa [`blocco-sicurezza.md`](../../workforce/templates/blocco-sicurezza.md). È una difesa aggiuntiva: **le garanzie reali sono l'hook e il PolicyEngine**.

## 5. Isolamento dei tenant
- Cartelle, registro e approvazioni sono separati per tenant; il bus rifiuta messaggi tra tenant diversi.
- Agenti e control plane girano con lo stesso utente del sistema operativo. Un agente con la shell potrebbe quindi leggere ciò che legge quell'utente, attraverso i comandi ammessi ([ADR-013](adr/ADR-013-agenti-di-sviluppo-permessi-su-file-shell-e-git.md)).
- Per questo il codice **rifiuta i reparti cliente** finché non esiste l'esecuzione con un utente dedicato. Container e archivio di segreti per tenant non sono realizzati.

## 6. Lezioni
- Fonti ammesse: correzioni del CEO e dati del registro.
- Mai contenuti marcati come esterni.
- Una lezione resta una proposta finché non è approvata (doc 11).

## 7. Segreti
- Il token del bot sta in una variabile d'ambiente o in un file leggibile solo dall'utente, mai nel repository.
- I segreti di WhatsApp si leggono da file.
- Token, chiavi, password e altri dati riconoscibili sono oscurati prima di finire nel registro ([SecretRedactor.cs](../../src/GECO.Omni.Workforce.Domain/SecretRedactor.cs)). Il riconoscimento è per forma: non può coprire ogni caso.

## 8. Telegram e accesso
- Il bot ascolta un solo ID utente. Gli altri messaggi sono ignorati e registrati.
- `/licenzia` richiede una conferma scritta; `/pausa tutti` e `/riprendi tutti` una conferma con pulsante.
- `/pausa tutti` ferma l'organizzazione: interrompe i turni in corso e blocca ogni strumento.
