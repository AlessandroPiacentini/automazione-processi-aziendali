# Motore di montaggio

| File | Compito |
|---|---|
| `worker.py` | Legge la coda ed esegue un job alla volta |
| `worker_ctl.ps1` | Avvia, ferma e mostra lo stato del worker come attività pianificata |
| `prepara.py` | Trascrizione, analisi, copia leggera, sincronizzazione dello schermo |
| `render.py` | Monta le lezioni 16:9 da `montaggio.json` |
| `verticale2.py` | Monta i video 9:16 da `verticale2.json`, grafica in Remotion |
| `verticale.py` | Prima versione dei video 9:16, tutta in ffmpeg |
| `qc.py` | Report di qualità da leggere |
| `transcribe_cli.py`, `cuda_setup.py` | Trascrizione con faster-whisper e librerie CUDA |

| Cartella | Contenuto |
|---|---|
| `v3/` | `ascolto` (parole e suoni), `bordi` (tagli), `qc` (controllo bloccante), `roomtone` (fondo ambiente), `latenza` (ritardo dei filtri), `da_segmenti` e `collaudo` (conversione dei piani scritti in secondi) |
| `geco/` | Funzioni comuni: ffmpeg, percorsi, analisi del testo |
| `tools/` | Strumenti singoli: tagli da secondi, pause, bordi, sottotitoli, sincronizzazione, unione di parti |

Schemi dei piani e opzioni: [wiki/motore](../wiki/motore/panoramica.md).
