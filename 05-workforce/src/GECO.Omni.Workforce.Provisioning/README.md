# Workforce.Provisioning

Trasforma un manifest in un agente avviabile.

- [AgentProvisioner.cs](AgentProvisioner.cs) genera le istruzioni (blocco di sicurezza, ruolo, mansione, regole), i permessi statici e l'hook. Istruzioni e configurazione stanno in una cartella gestita, separata da quella di lavoro dell'agente. Per ogni turno scrive un token temporaneo e lo elimina alla fine.
- [GitWorkspaceProvider.cs](GitWorkspaceProvider.cs) prepara un worktree git per ogni compito di sviluppo, così l'agente non lavora sulla cartella principale.

I testi di partenza sono in [workforce/templates](../../workforce/templates).
