# Workforce.Abstractions

Interfacce e tipi condivisi. Nessuna logica e nessuna dipendenza da altri progetti.

- Bus e messaggi: `IAgentBus`, `BusMessage`
- Decisioni: `IPolicyEngine`, `IMessagePolicy`, `IApprovalStore`, `IBudgetLedger`
- Esecuzione: `IAgentRuntime`, `AgentRunRequest`, `AgentRunEvent`, `AgentRunResult`
- Nodi: `NodeProtocol`, `NodeRemote`
- Mondo esterno: `IExternalWorld` (CRM, WhatsApp, social), `IUserChannel`

Serve a cambiare un adattatore, per esempio il canale verso la persona, senza toccare il nucleo.
