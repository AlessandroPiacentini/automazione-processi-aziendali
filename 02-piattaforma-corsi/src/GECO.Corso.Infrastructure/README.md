# GECO.Corso.Infrastructure

Tutto ciò che tocca database, file, email e conversione dei video.

**Dipende da:** [Domain](../GECO.Corso.Domain/README.md) e [Import](../GECO.Corso.Import/README.md), di cui riusa la conversione video.
**Lo usa:** [Web](../GECO.Corso.Web/README.md).

| File | Contenuto |
|---|---|
| [Persistence/CorsoDbContext.cs](Persistence/CorsoDbContext.cs) | Tabelle del database SQLite; le modifiche allo schema sono in `Migrations` |
| [Seeding/CatalogoSeed.cs](Seeding/CatalogoSeed.cs) | Catalogo iniziale: aggiunge ciò che manca, non cambia ciò che esiste |
| [Seeding/test-lezioni.json](Seeding/test-lezioni.json) | Domande dei quiz di esempio |
| [Services/InviteService.cs](Services/InviteService.cs) | Inviti e reimpostazione della password |
| [Services/ProgressService.cs](Services/ProgressService.cs) | Avanzamento e completamento delle lezioni |
| [Services/Telemetria.cs](Services/Telemetria.cs) | Raccolta di come vengono guardati i video |
| [Services/AnalisiService.cs](Services/AnalisiService.cs) | Statistiche di vendita e di studio, indicazioni automatiche |
| [Content/ContenutiService.cs](Content/ContenutiService.cs) | Gestione di moduli, lezioni, copertine e allegati |
| [Content/Conversione.cs](Content/Conversione.cs) | Coda di conversione, un video alla volta |
| [Video/VideoTokenService.cs](Video/VideoTokenService.cs) | Link video firmati e a scadenza |
| [Video/VideoPathGuard.cs](Video/VideoPathGuard.cs) | Blocca la richiesta di file fuori dalla cartella della lezione |
| [Mailing/Mailing.cs](Mailing/Mailing.cs) | Testi e invio delle email |
