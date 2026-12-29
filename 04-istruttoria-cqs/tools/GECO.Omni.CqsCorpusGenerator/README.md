# CqsCorpusGenerator

Genera 25 PDF puliti di cinque tipi (OBIS/M, comunicazione di cedibilità INPS, Allegato B1, certificazione unica, SECCI), ciascuno con un file JSON che contiene i valori esatti. Serve a misurare l'estrazione: la risposta giusta è nota per costruzione.

Tutti i dati sono di fantasia.

```bash
dotnet run --project tools/GECO.Omni.CqsCorpusGenerator -- <cartella-di-uscita>
```

Il comando va lanciato dalla radice del progetto. Senza argomento scrive in [`data/cqs-demo/corpus/D1`](../../data/cqs-demo/corpus/D1) e sostituisce i file con lo stesso nome.

È il primo da eseguire: gli altri due generatori riusano alcuni suoi file.
