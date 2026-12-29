# Workforce.Domain

Le regole che non dipendono da file, rete o database.

- [CapabilityCatalog.cs](CapabilityCatalog.cs): traduce una chiamata a uno strumento nella capacità richiesta. Uno strumento sconosciuto non ha capacità, quindi è negato.
- [PermissionSet.cs](PermissionSet.cs): consentiti, con approvazione, vietati.
- [ToolCallHasher.cs](ToolCallHasher.cs): forma canonica degli argomenti e hash SHA-256, su cui si basano le approvazioni.
- [SecretRedactor.cs](SecretRedactor.cs): oscura token, chiavi e password.
- [WorkspacePaths.cs](WorkspacePaths.cs): verifica che un percorso resti nella cartella di lavoro, anche attraverso collegamenti simbolici.
- [BusToolDefinitions.cs](BusToolDefinitions.cs): definizione unica degli strumenti `geco-bus`.
- [CronSchedule.cs](CronSchedule.cs), [TailnetAddress.cs](TailnetAddress.cs): orari ricorrenti e indirizzi ammessi per `http`.
