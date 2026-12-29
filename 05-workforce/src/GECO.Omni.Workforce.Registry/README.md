# Workforce.Registry

Legge i manifest YAML, li valida e tiene l'organigramma.

- [AgentManifestParser.cs](AgentManifestParser.cs): validazione con lo [schema JSON](../../docs/workforce/schemas/agent.schema.json), incorporato nella build.
- [OrgValidator.cs](OrgValidator.cs): regole tra agenti, come permessi e budget contenuti in quelli del responsabile.
- [AgentLifecycle.cs](AgentLifecycle.cs): bozza, prova, attivo, sospeso, licenziato. Solo la persona può cambiare stato.
- [DepartmentTemplate.cs](DepartmentTemplate.cs), [Tenants.cs](Tenants.cs): reparti di sviluppo e loro isolamento.
- [ImprovementPatches.cs](ImprovementPatches.cs): i quattro tipi di modifica che il miglioramento può proporre.

Se i dati non sono coerenti l'avvio si ferma con un messaggio.
