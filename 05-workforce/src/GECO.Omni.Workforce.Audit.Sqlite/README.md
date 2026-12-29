# Workforce.Audit.Sqlite

Il registro degli eventi. [SqliteWorkforceAudit.cs](SqliteWorkforceAudit.cs) adatta al dominio Workforce il registro di `GECO.Omni.Audit.Sqlite`.

- Un file e una catena di hash per ogni tenant.
- I segreti sono oscurati prima della scrittura.
- `/audit verify` ricalcola la catena e segnala il punto in cui si interrompe; `/trace <id>` ricostruisce la storia di una richiesta.

Limite: la catena rivela una modifica parziale, ma non è firmata. Chi può riscrivere tutto il file può ricalcolarla.
