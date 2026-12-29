# Test

| File | Cosa verifica |
|---|---|
| `test_worker.py` | Percorsi fuori dalla cartella, argomenti ffmpeg vietati, job non validi, ordine della coda, annullamento, timeout, ripresa dopo un'interruzione |
| `test_analisi.py` | Divisione in frasi, marcatori a voce, riprese ripetute, confronto con lo script |
| `test_bordi.py` | Parole intere, parole scartate escluse, pause accorciate, tagli nel silenzio e sulla griglia dei fotogrammi, misura del ritardo audio |

L'audio è generato dai test. I test del worker funzionano solo su Windows; due richiedono ffmpeg.
