# Workforce.Policy

Il punto in cui si decide.

**[PolicyEngine.cs](PolicyEngine.cs)** valuta ogni uso di uno strumento, in quest'ordine:

1. il sistema è in pausa?
2. l'agente esiste ed è in servizio?
3. lo strumento è nel catalogo?
4. resta budget per oggi?
5. il manifest lo consente?
6. serve un'approvazione? È così per le capacità critiche, per un agente in prova con rischio medio o superiore, e per il rischio alto quando la sessione ha letto contenuti esterni.

Se serve, cerca un'approvazione valida per quegli argomenti esatti e la consuma. La decisione è scritta nel registro prima di essere restituita: se la scrittura fallisce, la risposta è no.

**[MessagePolicy.cs](MessagePolicy.cs)** controlla i messaggi tra agenti: chi può delegare a chi, motivazione obbligatoria, scadenze, separazione tra tenant.
