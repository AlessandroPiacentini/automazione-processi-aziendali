# ADR-004 — Control plane centralizzato sul VPS, nodi esecutori

**Stato:** Accettato · **Data:** 16/11/2026

**Aggiornamento:** superato in parte. Oggi il control plane gira sul PC in un solo processo (ADR-010); i nodi usano HTTP con una chiave propria e non gRPC con mTLS (ADR-012, ADR-015). Il VPS è un segnaposto sospeso e la memoria degli agenti non è realizzata.

## Contesto
Il sistema usa più macchine (PC fisso spesso spento, portatile, VPS). Stato, sicurezza e audit devono essere sempre disponibili e coerenti.

## Decisione
Gateway, Bus, Registry, Scheduler, Policy, Audit e Memoria girano sul VPS (sempre acceso). Ogni macchina esegue un Node Agent che apre una connessione gRPC (mTLS, rete privata) verso il control plane ed esegue i task assegnati.

## Conseguenze
- Vantaggio: Il CEO è sempre raggiungibile e le richieste vengono accodate anche con i PC spenti.
- Vantaggio: Aggiungere una macchina = Node Agent + manifest.
- Limite: Il VPS è un punto critico → backup dell'audit e dello stato, monitoraggio.
