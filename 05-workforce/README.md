# GECO.Workforce

Un'organizzazione di agenti AI che si comanda da Telegram: si scrive (o si detta) una richiesta, un agente la prende in carico e la porta a termine.
Ogni azione che un agente tenta passa da un controllo scritto nel codice; quelle rischiose partono solo dopo l'approvazione di una persona.

Autore: Alessandro Piacentini. Il codice usa alcuni moduli di [libreria-omni](../libreria-omni/README.md).

## Il problema

Un modello linguistico sa scrivere un messaggio, spostare un appuntamento o modificare un file. Non è però affidabile come guardiano di se stesso: può fraintendere, o seguire istruzioni nascoste nel testo che sta leggendo (la cosiddetta *prompt injection*).
Se lo si collega a un calendario o a un canale con i clienti, serve qualcosa di esterno al modello che decida cosa può fare, che chieda conferma e che tenga traccia.

La regola del progetto è: **il modello propone, il codice decide ed esegue i controlli**. Le istruzioni date agli agenti aiutano, ma nessuna garanzia dipende dal fatto che le seguano.

## Il flusso

```mermaid
graph TD
  P["Persona su Telegram"] -->|testo o vocale| GW["Gateway: accetta un solo ID utente"]
  GW --> R["Router: risposta, comando, @agente oppure direttore"]
  R --> BUS[("Bus su SQLite")]
  BUS --> RUN["Runner: pausa, budget, nodo"]
  RUN --> CC["Agente: sessione Claude Code"]
  CC -->|ogni uso di uno strumento| H["Hook PreToolUse"]
  H --> PE{"PolicyEngine"}
  PE -->|negato| CC
  PE -->|consentito| T["Strumento, es. Google Calendar"]
  PE -->|serve approvazione| CC
  CC -->|request_approval| AP["Richiesta con i valori reali"]
  AP --> P
  P -->|approva| ST[("Approvazione monouso, legata all'hash")]
  ST --> PE
  PE --> AUD[("Registro concatenato con hash")]
  BUS --> AUD
```

Esempio: «Sposta la riunione di domani alle 15». Il direttore passa la richiesta all'agente del calendario. L'agente legge l'agenda e prova a modificare l'evento: il PolicyEngine lo ferma perché serve un'approvazione. L'agente la chiede, la persona vede su Telegram i valori esatti e approva. L'agente ripete la stessa chiamata e questa volta passa, una volta sola.

## Cosa fa

- **Instradamento.** Una risposta a un messaggio torna all'agente che lo ha scritto, i comandi `/...` li gestisce il codice, `@agente` sceglie il destinatario. Il resto va al direttore (`dir.generale`), che passa la richiesta alla persona giusta. Se il direttore è disattivato subentrano regole a parole chiave e un piccolo classificatore.
- **Approvazioni** con pulsanti Approva, Modifica, Rifiuta, Dettagli.
- **Gerarchia.** Un agente delega solo ai propri riporti e non può avere permessi che il suo responsabile non ha.
- **Assunzioni.** L'agente HR prepara la proposta di un nuovo agente; dopo l'approvazione lo crea il codice, sempre in prova.
- **Reparti di sviluppo.** Test, copertura e revisione sono verificati dal codice prima di proporre un merge.
- **Contenuti esterni in quarantena** e **azioni in uscita controllate** (vedi i limiti più sotto).
- **Riepiloghi** giornalieri e settimanali ricavati dal registro, senza usare il modello.
- **Miglioramento controllato.** Il sistema propone modifiche ai manifest e le misura; si applicano solo dopo un'approvazione e si annullano se i risultati peggiorano.

## Scelte tecniche

| Scelta | Come funziona | Dove |
|---|---|---|
| Punto unico di decisione | Tutto è vietato salvo ciò che manifest e catalogo consentono. Un errore, o un registro non scrivibile, vale come divieto | [PolicyEngine.cs](src/GECO.Omni.Workforce.Policy/PolicyEngine.cs), [catalogo](workforce/agents/_catalogo-permessi.yaml) |
| Hook che blocca in caso di guasto (*fail-closed*) | Claude Code interroga il sistema prima di ogni strumento. Se la risposta non arriva in tempo, lo strumento non parte | [Relay.cs](src/GECO.Omni.Workforce.HookRelay/Relay.cs), [ClaudeCodeManagedSettings.cs](src/GECO.Omni.Workforce.Runtime.ClaudeCode/ClaudeCodeManagedSettings.cs) |
| Approvazione legata all'hash | Vale per quell'agente, quello strumento e quegli argomenti esatti; si consuma al primo uso e scade 30 minuti dopo l'approvazione | [ToolCallHasher.cs](src/GECO.Omni.Workforce.Domain/ToolCallHasher.cs), [SqliteApprovalStore.cs](src/GECO.Omni.Workforce.Storage.Sqlite/SqliteApprovalStore.cs) |
| Identità non dichiarabile | Agente e tenant si ricavano dalla sessione o da un token che vale un solo turno, mai da ciò che l'agente scrive | [ADR-009](docs/workforce/adr/ADR-009-enforcement-hook-e-configurazione-gestita.md), [ADR-010](docs/workforce/adr/ADR-010-host-unico-fase-1-e-api-del-bus.md) |
| Budget di token | Tetto giornaliero per agente. Superato il tetto il turno si interrompe e i compiti slittano di un'ora | [SqliteBudgetLedger.cs](src/GECO.Omni.Workforce.Storage.Sqlite/SqliteBudgetLedger.cs), [AgentTaskRunner.cs](src/GECO.Omni.Workforce.Orchestration/AgentTaskRunner.cs) |
| Quarantena | Il testo scritto da estranei lo legge un modello senza strumenti, che può solo riempire uno schema chiuso. Il codice ricostruisce i campi e segnala le istruzioni sospette | [Quarantine.cs](src/GECO.Omni.Workforce.Orchestration/Quarantine.cs), [ClaudeQuarantineModel.cs](src/GECO.Omni.Workforce.Runtime.ClaudeCode/ClaudeQuarantineModel.cs) |
| Scheduler e nodi | Un compito va alla macchina che ha le capacità richieste. I nodi chiamano il control plane, quindi non aprono porte | [PlacementPlanner.cs](src/GECO.Omni.Workforce.Scheduling/PlacementPlanner.cs), [NodeAgent.cs](src/GECO.Omni.Workforce.NodeAgent/NodeAgent.cs) |
| Registro concatenato | Ogni evento contiene l'hash del precedente: una modifica successiva si scopre con `/audit verify`. Segreti e password sono oscurati prima della scrittura | [SqliteWorkforceAudit.cs](src/GECO.Omni.Workforce.Audit.Sqlite/SqliteWorkforceAudit.cs), [SecretRedactor.cs](src/GECO.Omni.Workforce.Domain/SecretRedactor.cs) |

## Struttura

```
src/             16 progetti .NET 10            -> src/README.md
tests/           15 progetti di test            -> tests/README.md
workforce/       agenti, permessi, nodi, regole -> workforce/README.md
docs/workforce/  documentazione e decisioni     -> docs/workforce/README.md
```

Indici: [src](src/README.md), [tests](tests/README.md), [workforce](workforce/README.md), [documentazione](docs/workforce/README.md). Per una visione d'insieme: [Il sistema com'è fatto](docs/workforce/16-sistema-come-e-fatto.md).

## Avvio locale

Requisiti e passi sono ricavati dal codice di avvio; non sono stati rieseguiti su una macchina pulita.

Serve:

1. **.NET 10 SDK** e la cartella `libreria-omni` accanto a `05-workforce` (i progetti la compilano dai sorgenti).
2. **Claude Code CLI** installato e con l'accesso già fatto. All'avvio il sistema esegue `claude --version`.
3. Su Windows, **Git for Windows**: l'hook gira in Git Bash e usa il suo comando `timeout`.
4. Un **bot Telegram** creato con BotFather e il proprio ID utente numerico.

Facoltativi: `ffmpeg` per i vocali (la trascrizione è locale; il modello Whisper si scarica al primo uso), il connettore Google Calendar attivo sull'account Claude, Tailscale per nodi su altre macchine.

```powershell
dotnet build GECO.Omni.Workforce.slnx
$env:Workforce__Telegram__BotToken = "<token del bot>"
$env:Workforce__Telegram__CeoUserId = "<id numerico>"
dotnet run --project src/GECO.Omni.Workforce.ControlPlane
```

Con una configurazione non valida (per esempio senza ID utente) il programma si ferma e spiega il motivo. Ascolta solo in locale, su `http://127.0.0.1:5199`; i dati vanno in `~/.geco-workforce`.
Per un uso stabile il token può stare in un file (`Workforce:Telegram:BotTokenFile`) e [install-controlplane.ps1](src/GECO.Omni.Workforce.ControlPlane/install-controlplane.ps1) registra l'avvio automatico. Il primo messaggio utile è `/help`.

## Test

```powershell
dotnet test GECO.Omni.Workforce.slnx --filter "Category!=Integration"
```

1.121 test, in 15 progetti. I test marcati `Integration`, quasi tutti con il vero Claude Code, sono esclusi da questo conteggio. Dettagli in [tests/README.md](tests/README.md).

## Stato reale e limiti

- **Uso reale:** una prova di pochi giorni con Telegram e Google Calendar. Non è un sistema in produzione.
- **Vendita e social non sono collegati.** L'agente `sales.lead-setting`, la quarantena e i controlli sugli invii esistono e hanno test. CRM, social e WhatsApp usano però un'implementazione disattivata, `DisabledOutbound` in [WhatsApp.cs](src/GECO.Omni.Workforce.ControlPlane/WhatsApp.cs). Il client WhatsApp si può configurare, ma senza un CRM nessun numero è riconosciuto: non entra e non esce nulla.
- **Il `LeadCollector` non è avviato.** La classe che rileva i nuovi lead ([OutboundService.cs](src/GECO.Omni.Workforce.Orchestration/OutboundService.cs)) è usata solo nei test. Un collector per i social non esiste.
- **Nodi remoti e accensione via rete** sono provati solo dai test. Dei tre nodi descritti, due sono segnaposto sospesi.
- **Reparti per clienti:** il codice li rifiuta finché non esiste l'isolamento con un utente di sistema dedicato.
- **Il catalogo dei permessi non è una sandbox.** Build e test eseguono il codice del progetto con i diritti dell'utente che ha avviato il sistema.
- **Il registro rivela le modifiche, non le impedisce.** Chi può riscrivere l'intero file può ricalcolare la catena: non c'è una firma esterna.
- **Campi non ancora usati:** nei manifest `memoria`, `kpi`, `escalation`, `modello.escalation` e `budget.priorita` sono accettati, ma nessuna logica li applica. Non c'è una memoria a lungo termine degli agenti.
- **Dipendenza dal CLI:** il comportamento degli hook dipende dalla versione di Claude Code. Le verifiche descritte negli ADR riguardano la 2.1.325.
