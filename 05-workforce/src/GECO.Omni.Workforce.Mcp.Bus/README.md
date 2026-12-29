# Workforce.Mcp.Bus

Il server MCP `geco-bus`. MCP è il protocollo con cui un modello usa strumenti esterni. È un client sottile: riceve la chiamata dell'agente e la inoltra al control plane con il token del turno.

Offre 28 strumenti, definiti in [BusToolDefinitions.cs](../GECO.Omni.Workforce.Domain/BusToolDefinitions.cs), tra cui `notify_user`, `ask_user`, `request_approval`, `hand_over`, `delegate_task`, `complete_task`, `propose_hire`, `request_merge` e `send_outbound`. Ogni agente vede solo quelli ammessi dal suo manifest.

L'agente non indica mai chi è: l'identità si ricava dal token.
