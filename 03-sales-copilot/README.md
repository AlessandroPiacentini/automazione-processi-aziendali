# Sales Copilot

Un assistente per le videochiamate di vendita: ascolta la conversazione sul proprio PC, la trascrive e mostra in una piccola finestra a che punto si è e cosa chiedere.
Dopo la chiamata prepara una trascrizione più accurata e un'analisi scritta.

Autore: Alessandro Piacentini. Playbook, prezzi e frasi inclusi sono un esempio: si sostituiscono con i propri.

## Il problema

In una chiamata di vendita è difficile ascoltare e controllarsi insieme. Gli errori tipici sono parlare troppo, dire il prezzo prima di aver capito il problema, promettere risultati, continuare a vendere quando l'altra persona ha già chiesto come pagare.
Rivedere la registrazione aiuta, ma dopo. Questo strumento li segnala mentre succedono.

## Come funziona

```mermaid
graph TD
    M[Microfono: chi vende] --> V[Rilevamento della voce, e taglio in frasi]
    P[Audio del PC: il cliente] --> V
    V --> W[Trascrizione con Whisper, sul PC]
    V --> R[Regole fisse, tempi di parola, fasi, allarmi]
    W --> R
    R --> F[Finestra sempre visibile]
    R -- obiezione, passo fatto, interesse --> C[Coach: modello linguistico, sul PC]
    C -- risposta valida --> F
    C -- errore, lentezza o risposta non valida --> T[Frase già pronta] --> F
    W --> S[Cartella della sessione, audio, trascrizione, numeri]
    S --> A[Analisi dopo la chiamata]
```

Microfono e audio del PC restano su due tracce separate: si sa chi parla senza doverlo indovinare dalla voce.

**Durante la chiamata** la finestra mostra fase e minuti, passo successivo della scaletta, percentuale di parola, durata del monologo, quattro punti da toccare, allarmi e un suggerimento.
**Dopo**, `copilot.analyze` ritrascrive l'audio con più precisione e chiede a Claude un'analisi rispetto al playbook.

## Scelte tecniche

| Scelta | Perché | Dove |
|---|---|---|
| Le regole decidono, il modello suggerisce | Un allarme deve essere prevedibile e verificabile | [rules.py](copilot/rules.py) |
| Coach con frase di riserva | Un modello piccolo può tardare o rispondere male: su obiezioni, interesse e scaletta c'è sempre un testo | [coach.py](copilot/coach.py) |
| Suggerimento scartato se esce dalla scaletta | Al suo posto vale la domanda prevista | [coach.py](copilot/coach.py) |
| Tutto sul PC durante la chiamata | L'audio e il testo non escono, con la configurazione predefinita | [config.yaml](config.yaml) |
| Taglio delle frasi lunghe nella pausa migliore | Whisper lavora male su parole spezzate | [segmenter.py](copilot/segmenter.py) |
| Filtro sulle frasi inventate | Su rumore e silenzio Whisper scrive testi mai detti | [stt.py](copilot/stt.py) |
| Stessa catena per diretta e registrazioni | Le regole si provano su chiamate passate | [replay.py](copilot/replay.py) |

Mappa dei moduli in [copilot/README.md](copilot/README.md), dettagli in [docs/architettura.md](docs/architettura.md).

## Installazione

Solo Windows: la cattura dell'audio del PC usa WASAPI, il sistema audio di Windows. La configurazione predefinita richiede una scheda NVIDIA. I test sono stati eseguiti con Python 3.12.

```powershell
pip install -r requirements.txt --extra-index-url https://download.pytorch.org/whl/cu121
ollama pull qwen2.5:3b-instruct
```

- La seconda riga serve perché quei pacchetti sono usati dal codice o dai test ma non sono elencati in `requirements.txt`.
- [Ollama](https://ollama.com) esegue il modello del coach sul PC. Senza, restano le regole e le frasi pronte.
- Il modello Whisper viene scaricato al primo avvio.
- Senza scheda NVIDIA impostare `stt.device: cpu` in `config.yaml`; la velocità in diretta non è stata provata.
- Per il replay serve `ffmpeg`; per l'analisi finale il programma `claude` (Claude Code).

## Uso

```powershell
python -m copilot --devices                # elenca microfoni e uscite
python -m copilot --lead "Mario Rossi"     # oppure avvia.bat
```

F8 avvia e ferma, F9 segna un momento, F10 nasconde la finestra. Conviene usare le cuffie. In `lead.md` si può scrivere una nota sul cliente prima della chiamata.

```powershell
python -m copilot.analyze sessions\<cartella>                 # analisi completa
python -m copilot.analyze sessions\<cartella> --no-claude     # solo trascrizione, tutto sul PC
```

**Replay**: fa passare una registrazione nella stessa catena. Il file deve avere tre tracce audio; la seconda è il microfono, la terza l'audio del PC.

```powershell
python -m copilot --replay call.mp4 --speed 4 --from 21:30 --to 25:00
python -m copilot --replay call.mp4 --speed 0 --headless --no-llm    # senza finestra, alla massima velocità
```

## Configurazione

- [config.yaml](config.yaml): soglie, fasi, frasi da riconoscere, scaletta di 16 passi, modelli.
- [playbook.md](playbook.md): prodotti, regole e obiezioni. Da sostituire con i propri.
- [prompts/](prompts): istruzioni per il coach e per l'analisi.
- `manuale: ""` in `config.yaml` è vuoto di proposito: può indicare un file di testo con il proprio metodo di vendita, letto solo dall'analisi. Se manca, l'analisi usa il playbook.

## Privacy

- **Bisogna avvisare l'altra persona che la chiamata viene registrata** e trascritta. La finestra lo ricorda, ma non lo fa al posto di chi vende.
- Durante la chiamata, con la configurazione predefinita, audio e testo restano sul PC. Con `coach.backend: claude_cli` il testo andrebbe invece ad Anthropic anche in diretta.
- **L'analisi finale invia ad Anthropic** la trascrizione, la nota sul cliente, il playbook, i numeri della sessione e un estratto delle ultime tre analisi, che possono riguardare altri clienti. L'audio non viene inviato. Con `--no-claude` non parte nulla.
- Le sessioni restano in `sessions/`, non cifrate, finché non si cancellano. Anche il replay lascia copie audio in `.cache/`.

## Test e misure

`python -m pytest tests -q`: 23 test. Coprono regole, taglio delle frasi e controllo delle risposte del coach; non coprono audio reale, trascrizione e finestra.

Tempi misurati su registrazioni in replay:

| Misura | Valore |
|---|---|
| Testo pronto dopo la chiusura della frase | 1,3 s mediana, 2,9 s massimo |
| Risposta del coach | 1,2 s |
| Ritardo dall'inizio di una frase lunga | fino a circa 10 s |

## Limiti

- **Non è stato provato con un microfono reale durante una chiamata**, solo su registrazioni.
- Le regole cercano parole precise: una frase detta in altro modo sfugge, una simile può dare un falso allarme.
- Pensato per una conversazione a due, in italiano. Se il cliente è più di uno, risulta come una sola voce.
- Il nome di chi vende ("Alessandro") è fisso nel codice e nelle trascrizioni.
- Senza cuffie la voce del cliente può rientrare nel microfono; un filtro la riduce, non la elimina.
- Nessun dato dice ancora se lo strumento migliora le vendite.
