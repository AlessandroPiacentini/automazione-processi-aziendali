# 06 — Nodi e scheduler

Un nodo è una macchina su cui può girare un agente. Nell'uso reale c'è stato un solo nodo, il PC locale. I nodi remoti sono realizzati e coperti dai test, anche con processi separati, ma non provati su dispositivi reali distinti.

## 1. Topologia
| Nodo | Stato | Note |
|---|---|---|
| `node.pc-fisso` | attivo | PC locale. Il control plane lo gestisce nello stesso processo |
| `node.vps` | sospeso | Segnaposto per un server |
| `node.relay-casa` | sospeso | Segnaposto per un dispositivo sempre acceso che ne risveglia altri |

## 2. Manifest nodo
Formato: [`schemas/node.schema.json`](schemas/node.schema.json). Esempi in uso: [`workforce/nodes/`](../../workforce/nodes).
```yaml
apiVersion: workforce.geco/v1
kind: Node
id: node.pc-fisso
tipo: workstation          # server | workstation | laptop
os: windows
sempre_acceso: false
wake_on_lan: { mac: "02:00:00:00:00:01", via: node.relay-casa, broadcast: "192.168.1.255" }
capacita: [claude-code, ffmpeg, connettore:google-calendar]
limiti: { sessioni_parallele: 6, sessioni_browser_parallele: 1 }
finestre: { disponibile: "always", non_disturbare: ["00:00-07:00"] }
tenant_ammessi: [personale]
stato: attivo
```

## 3. Agente di nodo
- Si registra con le capacità dichiarate dopo averle verificate, per esempio eseguendo `claude --version`.
- Invia un segnale di vita ogni 30 secondi. Dopo tre mancati è `offline`.
- Ritira i compiti con una richiesta che resta in attesa (*long poll*). Il control plane non chiama mai il nodo.
- Interrompe i compiti che il control plane non gli attribuisce più, così lo stesso lavoro non gira due volte.

Sul nodo gira solo Claude Code; Runner, decisioni e registro restano sul control plane ([ADR-014](adr/ADR-014-esecuzione-su-nodi-remoti.md)).

## 4. Scelta del nodo
```
candidati = nodi raggiungibili con tutte le capacità richieste,
            tenant ammesso e uno slot libero

se ce ne sono: preferenze dell'agente, poi carico minore,
               poi nodo sempre acceso per i compiti lunghi, poi id

se nessun nodo attivo potrà mai eseguirlo: errore, non resta in coda

altrimenti vale se_offline:
  wake_or_queue  accende un nodo compatibile se può, altrimenti accoda
  queue          accoda
  ask_ceo        chiede quale nodo accendere
```
Il tempo massimo di attesa è `sla`, 2 ore se non indicato; alla scadenza il CEO viene avvisato. Il risveglio non parte nelle fasce `non_disturbare`, salvo urgenze. La scelta è una funzione pura: [PlacementPlanner.cs](../../src/GECO.Omni.Workforce.Scheduling/PlacementPlanner.cs).

## 5. Lock delle risorse
Il browser di un nodo si occupa con un permesso a tempo, rinnovato ogni 60 secondi. Se il nodo cade, il permesso scade e il browser torna libero.

## 6. Resilienza
- Se un nodo cade durante un compito, il compito torna in coda. Dopo alcuni tentativi fallisce con un avviso.
- La sessione e i file non salvati con un commit restano sul nodo caduto: su un altro nodo il lavoro riparte dal ramo di base.
- Ogni passaggio finisce nel registro.

## 7. Aggiungere un nodo
1. Installare Claude Code sulla macchina ed eseguire l'accesso.
2. Aggiungere il manifest in `workforce/nodes/`.
3. Generare la chiave del nodo sul control plane. Il codice c'è (`NodeKeyStore.Enroll`), ma non è esposto da un comando.
4. Eseguire [install-node.ps1](../../src/GECO.Omni.Workforce.NodeHost/install-node.ps1) su Windows, o usare [geco-node.service](../../src/GECO.Omni.Workforce.NodeHost/geco-node.service) su Linux.

I comandi `/nodi` e `/nodi sveglia <nodo>` mostrano lo stato e accendono una macchina.
