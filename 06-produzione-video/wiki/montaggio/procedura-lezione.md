# Montare una lezione

1. Le riprese arrivano in `1_da_montare/`. Con `ffprobe` si controllano durata, risoluzione, HDR, rotazione.
2. Job `prepara.py` con `--schermo` e `--script`, se ci sono.
3. Leggere per intero `frasi.txt` e `analisi.md`: blocchi, riprese ripetute, errori.
4. Job `v3/ascolto.py PROGETTO --profilo lezioni`.
5. Scegliere gli intervalli di parole da tenere (`intervalli.json`) e lanciare `v3/bordi.py`.
6. Completare `montaggio.json`: scene a schermo, [grafiche](../motore/grafiche.md) agganciate alle parole, sigla e chiusura.
7. Confrontare con lo script; annotare cosa è stato tagliato e perché.
8. Job `render.py`, poi job `v3/qc.py`. Se fallisce, correggere e rifare con una versione nuova.
9. Guardare il foglio di fotogrammi.
10. Consegnare in `3_da_rivedere/` con file, durata, tagli di contenuto, punti da ascoltare.
