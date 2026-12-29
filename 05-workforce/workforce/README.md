# workforce

La configurazione dell'organizzazione. Sono file di testo: per aggiungere un agente o cambiarne i permessi non si modifica il codice.
Il control plane li legge e li valida all'avvio. Anche i test li leggono, quindi una modifica a id, campi o permessi può farli fallire.

```
agents/_catalogo-permessi.yaml   quale capacità serve per ogni strumento, e quanto è rischiosa
agents/personale/*.agent.yaml    un manifest per agente
nodes/*.node.yaml                le macchine
templates/*.md                   testi da cui nascono le istruzioni degli agenti
routing.yaml                     parole chiave per l'instradamento di riserva
```

## Agenti

| Agente | Stato | Compito |
|---|---|---|
| `dir.generale` | attivo | Riceve i messaggi e li passa a chi se ne occupa |
| `ops.calendario` | attivo | Google Calendar; riepilogo dell'agenda ogni giorno alle 7 |
| `ops.dev` | attivo | Sviluppo, in un worktree git per ogni compito |
| `staff.hr` | attivo | Prepara proposte di nuovi agenti e reparti |
| `mkt.content` | attivo | Contenuti e montaggio con ffmpeg |
| `mkt.social` | attivo | Commenti e bozze. I canali social non sono collegati |
| `sales.lead-setting` | attivo | Primo contatto con i lead fino all'appuntamento. CRM e WhatsApp non sono collegati |
| `staff.quarantena` | attivo | Descrive il lettore dei testi esterni, che è avviato dal codice e non come agente |
| `mgr.operations`, `mgr.marketing` | bozza | Fissano il tetto di permessi e budget della loro area; non eseguono compiti |

«Attivo» è lo stato nel manifest: indica che l'agente può ricevere compiti, non che i servizi esterni siano collegati.

## Manifest di un agente

Dice a chi riporta, quale modello usa, quali strumenti vede, cosa può fare da solo, cosa solo con approvazione e quanti token può spendere al giorno. Il formato è nello [schema](../docs/workforce/schemas/agent.schema.json) e spiegato in [Manifest agenti](../docs/workforce/05-manifest-agenti.md).

Alcune regole le impone il codice: un agente non può avere permessi o budget superiori a quelli del responsabile, e una capacità «critica» non può mai essere consentita senza approvazione.

## Instradamento

Di norma ogni messaggio nuovo arriva a `dir.generale`. Le regole di `routing.yaml` contano solo se il direttore non è in servizio: vince l'agente con più parole trovate; in caso di dubbio decide un piccolo classificatore oppure il sistema chiede. Scrivere `@agente` sceglie sempre il destinatario.

## Nodi

`node.pc-fisso` è la macchina locale. `node.vps` e `node.relay-casa` sono segnaposto sospesi. Indirizzi MAC e di rete sono inventati.
