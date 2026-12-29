# Motore: panoramica

Python 3.12, ffmpeg (con NVENC se la scheda video lo consente), faster-whisper large-v3 su GPU, Remotion 4 per le grafiche.

```
ripresa (1_da_montare)
  -> prepara.py             trascrizione, pause, riprese ripetute, livelli audio
  -> [Claude]               legge la trascrizione e scrive il piano (JSON)
  -> v3/ascolto.py          parole allineate all'audio, respiri, voci non trascritte
  -> v3/bordi.py            intervalli di parole -> punti di taglio
  -> render.py              lezioni 16:9
     verticale2.py          video 9:16
  -> v3/qc.py               riascolta il file finito; se fallisce il video non va in revisione
  -> 3_da_rivedere          approvazione di una persona
```

Tutto ciò che usa la GPU o dura più di qualche minuto si lancia come [job del worker](worker-e-job.md).

## Due generazioni
- **Prima**: i tagli si scrivono in secondi (`tagli.json`, `tools/piano_tagli.py`) e il controllo è `qc.py`, che produce un report da leggere.
- **v3**: i tagli si scrivono come intervalli di parole, i secondi li calcola il motore e il controllo è bloccante. Vedi [v3](v3.md).

`verticale.py` è la prima versione dei video verticali (tutta in ffmpeg); [`verticale2.py`](verticale2.md) usa Remotion per la grafica.
