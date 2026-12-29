# Montare un video verticale

1. Job `prepara.py` sulla ripresa verticale.
2. Leggere `frasi.txt` e lo script. Se sono registrati più ganci, sceglierne **uno**.
3. Job `v3/ascolto.py PROGETTO`, scelta degli intervalli di parole, poi `v3/bordi.py PROGETTO PROGETTO/intervalli.json --piano verticale2.json`.
4. Completare [`verticale2.json`](../motore/verticale2.md): titolo, schede, parole evidenziate, correzioni dei nomi, invito finale.
5. Job `verticale2.py`, poi job `v3/qc.py`.
6. Foglio di fotogrammi ogni 3 secondi: rotazione, titolo, schede, sottotitoli.
7. Consegnare in `3_da_rivedere/`.

Per i piani scritti in secondi: `tools/piano_tagli.py` costruisce i segmenti da `tagli.json`, `tools/stringi_pause.py` accorcia le pause,
`tools/aggancia_minimi.py` sposta i bordi caduti sulla voce.
