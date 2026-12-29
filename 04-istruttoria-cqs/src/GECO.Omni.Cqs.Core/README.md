# Core

Regole specifiche della cessione del quinto.

## Usato da Server e demo

- [`Quota/`](Quota): rata massima pari a un quinto del netto (DPR 180/1950), cumulo con altre trattenute, minimo vitale per i pensionati. Per un pensionato il cumulo resta entro un solo quinto. `QuotaCedibileCalcoloDominio` lo collega al motore generico.
- [`Aml/`](Aml): ricerca del nominativo in una lista su file. La lista del repository è fittizia. `StubSicLookup` è un segnaposto: nessun passo lo consulta.

## Prima versione, coperta dai test ma non collegata alle applicazioni

- `Estrazione/`: estrattori con schemi scritti nel codice, compresa la lettura di immagini con un modello visivo.
- `Validazione/QualitaImmagine.cs`: nitidezza e inclinazione di una foto.
- `Coerenza/`, `Completezza/`, `Fascicolo/`, `Governance/`, `Audit/`, `Galleria/`: gli altri passi del flusso originale.

`AddCqsCore()` registra questi servizi, ma né il Server né la demo lo chiamano.
