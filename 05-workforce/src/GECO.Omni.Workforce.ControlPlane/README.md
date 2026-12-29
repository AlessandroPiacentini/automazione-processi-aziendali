# Workforce.ControlPlane

Il programma principale. Collega i moduli, apre gli endpoint HTTP locali e avvia i cicli in sottofondo.

- [ControlPlaneApp.cs](ControlPlaneApp.cs): composizione, endpoint dell'hook e del bus, avvio dei cicli.
- [WorkforceSettings.cs](WorkforceSettings.cs), [appsettings.json](appsettings.json): configurazione e controlli all'avvio.
- [CronTriggerService.cs](CronTriggerService.cs), [ReportScheduler.cs](ReportScheduler.cs): attività a orario e riepiloghi.
- [NodeEndpoints.cs](NodeEndpoints.cs), [NodeCommandBroker.cs](NodeCommandBroker.cs), [RemoteExecution.cs](RemoteExecution.cs): nodi remoti.
- [WhatsApp.cs](WhatsApp.cs): client e webhook firmato, più `DisabledOutbound`, l'implementazione disattivata usata oggi per CRM e social.
- [install-controlplane.ps1](install-controlplane.ps1): avvio automatico all'accesso a Windows. `-DryRun` mostra i passi senza eseguirli.

Impostazioni minime: `Workforce:Telegram:CeoUserId` e il token del bot. Vedi il [README principale](../../README.md#avvio-locale).
