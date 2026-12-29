# CqsImageSpikeGenerator

Genera cinque foto degradate (inclinazione, rumore, compressione) per una prima prova della lettura da immagine. Il campione è piccolo: dà un'indicazione, non una misura.

Tutti i dati sono di fantasia.

```bash
dotnet run --project tools/GECO.Omni.CqsImageSpikeGenerator -- <cartella-di-uscita>
```

Il comando va lanciato dalla radice del progetto. Senza argomento scrive in [`data/cqs-demo/corpus/spike-immagini`](../../data/cqs-demo/corpus/spike-immagini) e sostituisce i file con lo stesso nome.

Richiede il corpus `D1`.
