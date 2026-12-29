# Abstractions

Tipi e interfacce del dominio CQS, senza logica applicativa salvo la riconciliazione fra documenti.

- `Documents/`: pratica, documento, campo estratto e `CrossDocumentReconciler`, che confronta lo stesso dato letto su più documenti.
- `Domain/`: tipi di documento e platee (dipendente privato, dipendente statale, pensionato).
- `Ports/`: interfacce implementate in [`Cqs.Core`](../GECO.Omni.Cqs.Core/README.md), per esempio calcolo della quota, screening antiriciclaggio, consultazione SIC.
- `Results/`: risultati restituiti dalle interfacce.
