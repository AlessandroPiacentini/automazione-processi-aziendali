# Worker e job

`engine/worker.py` legge `jobs/queue/` ogni 2 secondi ed esegue **un job alla volta**, in ordine di data del file. Il job passa in
`jobs/running/`, poi in `jobs/done/` o `jobs/failed/`, con accanto `<job>.result.json` (esito, durata, errore, file prodotti).
Log in `logs/<job>.log`.

È pensato per girare come attività pianificata di Windows con nome `GECO-Video-Worker`; `engine/worker_ctl.ps1 status|start|stop|restart` la controlla.

## Tipi di job
```json
{"type":"python","script":"prepara.py","args":["1_da_montare/ripresa.MOV","--nome","L1"]}
{"type":"python","script":"render.py","args":["2_in_lavorazione/L1/montaggio.json"]}
{"type":"python","script":"v3/ascolto.py","args":["2_in_lavorazione/L1","--profilo","lezioni"]}
{"type":"ffmpeg","tool":"ffprobe","args":["1_da_montare/ripresa.MOV"]}
{"type":"transcribe","input":"1_da_montare/ripresa.MOV","model":"large-v3","language":"it"}
{"type":"remotion","composition":"Punti","props_file":"2_in_lavorazione/L1/punti.json","output":"2_in_lavorazione/L1/punti.mp4"}
```

## Limiti
- Quattro tipi ammessi, nessun comando libero, nessuna shell. Un campo non previsto fa rifiutare il job.
- `python` esegue solo script dentro `engine/`.
- Ogni percorso deve stare nella cartella del progetto, anche se scritto dentro un filtro ffmpeg. Rifiutati `..`, percorsi di rete e protocolli.
- Vietate le opzioni `-safe` e `-protocol_whitelist` e la cattura di schermo, webcam e microfono.
- `timeout_seconds`: predefinito 6 ore, massimo 24. Allo scadere si chiude l'intero albero di processi.

Il controllo riguarda i job, non il codice degli script: chi può modificare `engine/` può far eseguire qualsiasi cosa.

## Annullare e riprendere
Un file vuoto `jobs/cancel/<nome_job>` ferma il job in corso; `jobs/cancel/TUTTI` ferma qualunque job. Se il worker si chiude durante un job, al
riavvio quel job finisce in `failed` con il motivo e la coda riprende.
