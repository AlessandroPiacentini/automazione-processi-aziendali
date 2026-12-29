# Workforce.NodeAgent

La logica di un nodo, usata sia dal control plane per la macchina locale sia da `NodeHost`.

- [NodeAgent.cs](NodeAgent.cs): si registra, invia un segnale di vita ogni 30 secondi, ritira i compiti e interrompe quelli che non gli appartengono più.
- [NodeAgentClient.cs](NodeAgentClient.cs): chiamate HTTP al control plane. È sempre il nodo a chiamare.
- [ProcessCapabilityProbe.cs](ProcessCapabilityProbe.cs): controlla che gli strumenti dichiarati, come `claude` o `ffmpeg`, ci siano davvero.

Protocollo descritto in [ADR-012](../../docs/workforce/adr/ADR-012-protocollo-nodo-agent.md).
