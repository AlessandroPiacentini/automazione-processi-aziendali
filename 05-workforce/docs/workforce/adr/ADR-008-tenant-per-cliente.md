# ADR-008 — Un tenant per cliente (riuso multi-tenancy GECO.Omni)

**Stato:** Accettato · **Data:** 16/11/2026

**Aggiornamento:** sono realizzati registro, stato e budget separati per tenant. Memoria, archivio di segreti e container per tenant non lo sono: per questo il codice rifiuta i reparti cliente (ADR-017).

## Contesto
Il CEO lavora per più clienti; codice, credenziali e conoscenza di un cliente non devono mai contaminare un altro.

## Decisione
Ogni cliente è un tenant GECO.Omni: memoria file-per-tenant, audit partizionato, credenziali nel secret store per tenant, workspace in container, budget dedicato. Il tenant `personale` contiene le aree interne.

## Conseguenze
- Il Bus filtra per tenant lato server; ORG-8 vieta comunicazioni dirette tra tenant.
- Lezioni condivisibili tra tenant solo anonimizzate e approvate dal CEO.
