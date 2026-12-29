# prepara.py e qc.py

## prepara.py
`python engine/prepara.py SORGENTE [--nome NOME] [--script SCRIPT.md] [--schermo SCHERMO.mp4] [--modello large-v3] [--solo-analisi]`

Crea `2_in_lavorazione/NOME/`:

| File | Contenuto |
|---|---|
| `progetto.json` | Sorgente, registrazione dello schermo, scarto di sincronizzazione |
| `audio16k.wav`, `proxy.mp4` | Audio per l'analisi e copia leggera del video |
| `trascrizione.json`, `parole.json` | Uscita di whisper e parole con tempi e probabilità |
| `frasi.txt` | Trascrizione leggibile con tempi e pause: è il file su cui si decidono i tagli |
| `analisi.json/.md` | Pause, marcatori a voce ("blocco 2", "taglia"), riprese ripetute, intercalari, parole incerte, differenze dallo script |
| `livelli.json` | Livello audio in dB ogni 20 ms |

`--schermo` trova lo scarto tra camera e registrazione dello schermo confrontando i due audio (cross-correlazione).

Limiti: whisper sposta i tempi delle parole di alcuni decimi e non trascrive i borbottii. Per i tagli precisi serve [v3](v3.md).

## qc.py
`python engine/qc.py 2_in_lavorazione/NOME [--trascrivi] [--render render.json | render_v.json]`

Produce `qc/qc.md` con durata, risoluzione, volume, neri, fermi immagine, tagli a metà parola, testo perso vicino ai tagli e i fotogrammi
prima e dopo ogni taglio. È un report da leggere; il controllo bloccante è `v3/qc.py`.
