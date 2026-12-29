# Architettura

I valori sono quelli di [config.yaml](../config.yaml).

## Dall'audio al testo

1. **Cattura.** Due flussi separati: microfono e audio in uscita dal PC. Se il PC non riproduce nulla, il flusso si interrompe: viene riempito con silenzio per restare allineato.
2. **Rientro.** Se l'audio del PC supera il microfono di oltre 6 dB, il microfono viene ignorato in quell'istante: è probabile che stia riprendendo le casse.
3. **Voce.** Silero VAD (*voice activity detection*, riconoscimento della presenza di voce) valuta blocchi di 32 ms.
4. **Taglio.** Una frase si chiude dopo 0,6 s di silenzio o a 12 s. Nel secondo caso il taglio cade nella pausa più netta degli ultimi 3 s.
5. **Trascrizione.** Una coda unica verso `large-v3-turbo`. Se non si carica, prova un altro formato numerico e poi il modello `small`, sempre sullo stesso dispositivo.
6. **Filtro.** Scarta frasi tipiche delle invenzioni di Whisper e quelle di una o due parole con bassa sicurezza.

Il ritardo su una frase lunga dipende soprattutto dal punto 4: la trascrizione parte quando la frase si chiude.

## Regole

[rules.py](../copilot/rules.py) non usa modelli.

| Segnale | Quando scatta |
|---|---|
| Tempo di parola | Verde fino al 45%, giallo fino al 55%, poi rosso. Valutato dopo 60 s di parlato |
| Monologo | Giallo a 45 s, allarme a 75 s. Si azzera dopo 2 s di voce del cliente |
| Durata | Giallo a 45 minuti, allarme a 50 |
| Prezzo anticipato | Prezzo detto prima di aver toccato costo di restare fermi o riepilogo |
| Frasi vietate | Promesse di risultato o guadagno, scarsità forzata, svalutazione dell'offerta |
| Acconto | Proposto entro 10 minuti da quando il cliente ha detto di non avere soldi |
| Segnale d'acquisto | Il cliente chiede come si paga: la finestra dice di smettere di vendere |
| Obiezioni | Budget, tempismo, fiducia, "ci devo pensare". La stessa classe non si ripete entro 45 s |

La **scaletta** ha 16 passi, spuntati quando chi vende pronuncia una frase riconosciuta. Il primo passo mancante è il prossimo suggerito; con un segnale d'acquisto si salta al pagamento.

## Coach

```mermaid
graph TD
    E[Obiezione, interesse, passo completato o controllo periodico] --> D{Modello libero, e raggiungibile?}
    D -- no --> T[Frase pronta]
    D -- sì --> Q[Richiesta con ultimi 4 minuti, stato e playbook]
    Q --> V{Risposta valida, entro 8 s?}
    V -- no --> T
    V -- sì --> M{Riguarda la scaletta, e ne resta dentro?}
    M -- fuori scaletta --> T
    M -- ok --> F[Finestra]
    T --> F
```

- La risposta deve essere JSON con i campi attesi; il testo è tagliato a 20 parole.
- Per i passi della scaletta deve essere una domanda e condividere almeno due parole chiave con quella prevista.
- Il controllo periodico (ogni 45 s) parte solo se il modello è raggiungibile e la conversazione è andata avanti.
- Tra due richieste passano almeno 30 s. Obiezioni e segnali d'acquisto non aspettano.
- `coach.backend` accetta `ollama` (predefinito, sul PC), `claude_cli` (invia il testo ad Anthropic) e `off`.

## Sessione

F8 crea `sessions/<data>_<cliente>/`:

| File | Contenuto |
|---|---|
| `mic.wav`, `loopback.wav` | Audio delle due voci. Assenti con `--no-wav` |
| `transcript.jsonl` | Frasi ed eventi, scritti durante la chiamata |
| `transcript.md`, `stats.json` | Trascrizione leggibile e numeri, scritti alla chiusura |
| `transcript_finale.md`, `analisi.md` | Prodotti dall'analisi |

## Analisi dopo la chiamata

[analyze.py](../copilot/analyze.py):

1. Ritrascrive i due file audio con una ricerca più accurata e un glossario. Se la scheda grafica non è disponibile usa il processore.
2. Compone il testo: [istruzioni](../prompts/analisi_call.md), manuale se presente, playbook, nota sul cliente, numeri, estratti di 2.500 caratteri delle ultime tre analisi, trascrizione.
3. Lo passa a `claude -p`, che lo invia ad Anthropic, e salva la risposta.

`--no-ritrascrivi` salta il primo passo, `--no-claude` si ferma dopo il primo e non invia nulla.

## Replay

[replay.py](../copilot/replay.py) estrae con `ffmpeg` due tracce e le immette al posto dell'audio dal vivo. I tempi si contano sull'audio e non sull'orologio, quindi le regole si comportano allo stesso modo a ogni velocità. Il coach risponde invece in tempo reale: per confronti ripetibili usare `--speed 0 --headless --no-llm`.
