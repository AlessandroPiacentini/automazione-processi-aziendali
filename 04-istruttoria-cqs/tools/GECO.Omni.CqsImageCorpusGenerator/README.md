# CqsImageCorpusGenerator

Genera immagini di buste paga, certificati di stipendio, OBIS/M e certificazioni uniche: scansioni pulite in `D3` e foto degradate in `D4`, con prospettiva, sfocatura e ombre a tre livelli di severità.

Tutti i dati sono di fantasia.

```bash
dotnet run --project tools/GECO.Omni.CqsImageCorpusGenerator -- <cartella-di-uscita>
```

Il comando va lanciato dalla radice del progetto. Senza argomento scrive in [`data/cqs-demo/corpus`](../../data/cqs-demo/corpus) e sostituisce i file con lo stesso nome.

Richiede il corpus `D1`. Scrive in `D3` e `D4` sotto la cartella indicata.
