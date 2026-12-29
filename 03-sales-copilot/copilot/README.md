# Moduli

In ordine di percorso, dall'audio alla finestra.

| Modulo | Compito |
|---|---|
| [\_\_main\_\_.py](__main__.py) | Opzioni da riga di comando, avvio in diretta o in replay |
| [audio.py](audio.py) | Cattura microfono e audio del PC, li porta a 16 kHz e li tiene allineati |
| [replay.py](replay.py) | Alternativa ad `audio.py`: legge le due tracce da una registrazione |
| [pipeline.py](pipeline.py) | Collega tutti i pezzi e decide quando interpellare il coach |
| [segmenter.py](segmenter.py) | Riconosce la voce (Silero VAD), taglia in frasi, scarta il rientro delle casse |
| [stt.py](stt.py) | Trascrive con faster-whisper e filtra le frasi inventate |
| [rules.py](rules.py) | Tempi di parola, fasi, allarmi, obiezioni, scaletta. Nessun modello |
| [coach.py](coach.py) | Chiede un suggerimento al modello, lo controlla, usa la frase pronta se serve |
| [ui.py](ui.py) | Finestra sempre in primo piano e tasti F8, F9, F10 |
| [session.py](session.py) | Salva audio, trascrizione e numeri |
| [analyze.py](analyze.py) | Programma separato per l'analisi dopo la chiamata |

`rules.py` riceve solo testo, tempi e configurazione: per questo si prova senza audio né scheda grafica.
Frasi, soglie e testi stanno in [config.yaml](../config.yaml), non nel codice.
