# GECO.Omni.Tools.Hil

**Human-In-the-Loop** per agenti GECO.Omni: espone `ask_user_question`, un tool che sospende
la run dell'agente in attesa di una risposta umana e la riprende quando l'utente risponde.

## Scopo

Tipico bisogno degli agenti autonomi: a un certo punto serve una conferma, una scelta o
un'informazione che solo l'umano puo' fornire. Invece di bloccare il thread (impraticabile su
scala), il tool segna un punto di sospensione: l'orchestratore vede
`ToolDispatchResult.RequestsSuspension = true`, persiste lo stato della conversazione e libera
le risorse. Quando l'umano risponde via un endpoint REST del consumer, lo stato viene caricato
e la conversazione riparte dal punto esatto in cui era stata interrotta.

Il flusso completo:

1. L'LLM decide di chiamare `ask_user_question` con `{question, context?}`.
2. Il tool genera una `AgentQuestion` (con `ResumeToken`, `TraceId`, `TenantId`, `TaskId`,
   `ExpiresAt`) e la persiste via `IAgentQuestionStore`.
3. Restituisce `RequestsSuspension = true` con payload `{status: "waiting_for_answer",
   question_id, expires_at}` — l'orchestratore sospende la run.
4. Un endpoint del consumer (fuori scope di questo pacchetto) raccoglie la risposta umana e
   chiama `_store.SetAnsweredAsync(questionId, answer, answeredBy)`.
5. Il consumer riavvia la run con il `ResumeToken`. Al re-tentativo, `AskUserQuestionTool` rileva
   `existing.Status == Answered`, restituisce il risultato `{status: "answered", answer, answered_by}`
   senza nuova sospensione, e l'LLM prosegue.

Il pacchetto fornisce inoltre un `AgentQuestionExpiryWorker` (`IHostedService`) che marca come
`Expired` le domande non risposte entro `ExpiresAt` (default 24h), e un `InMemoryAgentQuestionStore`
per dev/test. Per produzione il consumer deve registrare la propria implementazione di
`IAgentQuestionStore` (Mongo, SQL, Redis) **prima** di `AddHilTool()` — `TryAdd` garantisce
che la registrazione del consumer vinca.

`IHilContextAccessor` (Scoped) trasporta `TraceId`, `ResumeToken`, `TenantId`, `TaskId` correnti
nel record di domanda — il consumer popola l'accessor prima del run.

## Utilizzo

```csharp
using GECO.Omni.Tools.Hil.Extensions;

// Override raccomandato: store persistente prima della registrazione di default.
services.AddSingleton<IAgentQuestionStore, MongoAgentQuestionStore>();
services.AddHilTool();

// Prima del run:
var hil = scope.ServiceProvider.GetRequiredService<IHilContextAccessor>();
hil.Set(traceId, resumeToken, tenantId, taskId);
```

Nessuna sezione di configurazione dedicata: i parametri (TTL della domanda, etc.) sono
hardcoded nel tool (`DefaultExpiry = 24h`) e nello store; estensione futura.

## Tool esposti

| Nome tool | Sintesi |
|---|---|
| `ask_user_question` | Sospende la run e crea una `AgentQuestion`; al resume restituisce la risposta umana al modello come tool output. |

## Scenari ipotetici

1. **Conferma di operazione distruttiva** — un agente di amministrazione sta per cancellare
   record; lancia `ask_user_question("Confermi la cancellazione dei 142 record selezionati?")`
   e attende l'OK esplicito prima di procedere.
2. **Chiarimento di ambiguita'** — l'utente chiede "manda l'email a Mario"; in DB ci sono 3
   Mario; l'agente espone i tre candidati e chiede a quale si riferisca, poi riprende il flusso.
3. **Approvazione asincrona** — un agente sales prepara un'offerta, sospende per chiedere
   approvazione del manager via Slack; il manager risponde 4 ore dopo, l'agente riprende e
   invia l'offerta al cliente.

## Design notes

La sospensione e' **stateless lato thread**: nessun `Task.Delay`, nessun blocco. La continuita'
e' affidata a `ResumeToken` + store persistente. Questo permette scale orizzontale e
restart-resilience purche' lo `IAgentQuestionStore` non sia l'in-memory. Lo store in-memory
e' utile solo per single-process dev/test ed e' marcato come tale nei commenti.
