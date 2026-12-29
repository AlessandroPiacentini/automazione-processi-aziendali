# Produzione video

Un sistema con cui Claude monta video parlati a partire dalle riprese grezze: sceglie i tagli, aggiunge grafiche e sottotitoli,
controlla il risultato e lo consegna per l'approvazione. Produce lezioni orizzontali e video verticali per i social.

Autore: Alessandro Piacentini.

## Il problema

Chi registra una lezione sbaglia, si ripete, respira, fa pause. Ripulire il girato, sincronizzare lo schermo, preparare grafiche e sottotitoli
richiede ore di lavoro ripetitivo. Un modello linguistico capisce quale ripresa è quella buona, ma non sente l'audio: se decide da solo i
secondi a cui tagliare, mozza le parole.

La regola del progetto è: **Claude decide le parole da tenere, il codice calcola il punto esatto del taglio e controlla il risultato**.

## Il flusso

```mermaid
graph TD
  R["Riprese: camera e schermo"] --> P["Preparazione: trascrizione, pause, riprese ripetute"]
  P --> C["Claude legge e scrive il piano di montaggio"]
  W[("Wiki: regole, problemi noti, stato")] --> C
  C --> Q[("Coda di job su file")]
  Q --> K["Worker: un job alla volta, tipi e percorsi controllati"]
  K --> B["Calcolo dei tagli sull'audio"]
  B --> M["Montaggio: ffmpeg e grafiche Remotion"]
  M --> V{"Controllo del video finito"}
  V -->|difetti| C
  V -->|a posto| A["Revisione di una persona"]
  A -->|correzioni| C
```

## Cosa fa

- **Prepara il girato.** Trascrive in locale sulla GPU, trova pause, intercalari e frasi ripetute, confronta il parlato con lo script e allinea la
  registrazione dello schermo alla camera confrontando i due audio.
- **Taglia sull'audio.** Il motore cerca il silenzio vero attorno alle parole scelte e non entra mai in una parola. Se due parole sono attaccate lo segnala.
- **Monta.** Lezioni 16:9 con schermo, riquadro, sigla e grafiche; video 9:16 con titolo, sottotitoli parola per parola e schede animate.
  Converte l'HDR e porta il volume allo standard.
- **Riascolta il risultato.** Ritrascrive il video finito e lo confronta con quello che doveva contenere. Se manca una parola, resta un "taglia" o l'audio
  non dura quanto il video, il controllo fallisce.
- **Ricorda.** Regole ed errori già risolti stanno in una wiki che ogni sessione di Claude legge all'inizio e aggiorna alla fine. La stessa wiki
  coordina più sessioni in parallelo.

![Grafica generata dal progetto: le cinque fasi, dalla ripresa al controllo](wiki/immagini/schema.jpg)

## Scelte tecniche

| Scelta | Come funziona | Dove |
|---|---|---|
| Coda su file | Claude deposita un file JSON e legge l'esito. Il worker esegue un job alla volta, perché la GPU è una | [worker.py](engine/worker.py) |
| Job limitati | Quattro tipi ammessi, nessuna shell. Percorsi confinati nella cartella, anche dentro i filtri ffmpeg | [worker.py](engine/worker.py) |
| Parole, non secondi | Il piano indica intervalli di parole; i tempi li calcola il motore su energia e intonazione | [bordi.py](engine/v3/bordi.py) |
| Doppio ascolto | whisper scrive il testo, un secondo modello riallinea ogni parola all'audio | [ascolto.py](engine/v3/ascolto.py), [_allinea.py](engine/v3/_allinea.py) |
| Controllo bloccante | Verifica il file finito, non il piano. Esce con errore se trova un difetto | [qc.py](engine/v3/qc.py) |
| Soglie fuori dal codice | Un file di configurazione con due profili, lezioni e verticali | [config.json](engine/v3/config.json) |
| Grafiche come dati | Claude scrive testi e tempi; l'aspetto è in componenti React | [motion/](motion/README.md) |

## Struttura

```
CLAUDE.md   istruzioni che Claude legge a ogni sessione
wiki/       regole, procedure, schemi dei piani, problemi noti   -> wiki/index.md
engine/     motore Python                                        -> engine/README.md
motion/     grafiche animate in Remotion                         -> motion/README.md
tests/      test automatici                                      -> tests/README.md
```

Le cartelle dei video e della coda (`1_da_montare/`, `2_in_lavorazione/`, `3_da_rivedere/`, `4_pronti/`, `jobs/`, `logs/`) si trovano accanto a queste e
non fanno parte del repository.

## Avvio

Servono Windows, Python 3.12, Node.js 20 o superiore, ffmpeg e una scheda NVIDIA (è stato usato con 6 GB di memoria video).

```powershell
python -m venv .venv
.venv\Scripts\pip install -r requirements.txt
pip install -r requirements-allineamento.txt   # in un secondo ambiente Python
npm ci --prefix motion
.venv\Scripts\python engine\worker.py
```

Se il secondo ambiente non è il `python` di sistema, il suo percorso va nella variabile `ALLINEAMENTO_PYTHON`. I modelli vocali si scaricano al primo
uso. I caratteri tipografici vanno aggiunti a parte: vedi [grafiche](wiki/motore/grafiche.md).

## Test

```powershell
python -m pytest tests -q
```

51 test su worker, analisi del testo e calcolo dei tagli. Usano audio sintetico e non richiedono GPU. Trascrizione, allineamento, montaggio completo e
controllo finale dipendono da registrazioni reali, che non sono incluse.

## Limiti

- Funziona su Windows, con una GPU e un job alla volta.
- È tarato sulla lingua italiana e su una persona che parla in camera.
- Se whisper sbaglia una parola, il taglio vicino a quella parola è meno preciso.
- Il controllo automatico non sostituisce l'ascolto: i punti dubbi vengono elencati e li verifica una persona.
- Il worker limita i job, non il contenuto degli script in `engine/`.
- Remotion ha una licenza propria, gratuita per le aziende piccole.
