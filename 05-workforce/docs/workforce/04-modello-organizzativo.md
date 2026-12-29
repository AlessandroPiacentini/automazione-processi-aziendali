# 04 — Modello organizzativo

## 1. Livelli

| Livello | Ruolo |
|---|---|
| `ceo` | La persona. Obiettivi, approvazioni, assunzioni, budget |
| `direttore` | Riceve le richieste, risponde se può, altrimenti le passa a chi se ne occupa |
| `area_manager` | Coordina più manager. Previsto dallo schema, oggi non usato |
| `manager` | Tetto di permessi e budget della sua area; coordina i riporti |
| `operativo` | Esegue |
| `staff` | Funzioni trasversali: HR, quarantena |

**Regola dei consumi:** un livello che usa un modello esiste solo se aggiunge giudizio. Riepiloghi e miglioramento, per esempio, sono codice e non agenti.

## 2. Regole
| Regola | Contenuto | Dove è applicata |
|---|---|---|
| ORG-1 | Si delega solo ai propri riporti diretti | `MessagePolicy` |
| ORG-2 | Messaggi laterali solo se previsti da entrambi i manifest | `MessagePolicy` |
| ORG-3 | Si scala solo al proprio responsabile; chi non ne ha scala al CEO | `MessagePolicy` |
| ORG-4 | I permessi di un agente sono contenuti in quelli del responsabile | `OrgValidator` |
| ORG-5 | La somma dei budget dei riporti non supera quello del responsabile | `OrgValidator` |
| ORG-6 | Un agente non modifica il proprio manifest | `AgentLifecycle` |
| ORG-7 | Solo il CEO attiva, sospende e licenzia | `AgentLifecycle` |
| ORG-8 | Tenant diversi non comunicano | `MessagePolicy`, `OrgValidator` |
| ORG-9 | Chi scrive il codice, chi scrive i test di accettazione e chi revisiona sono agenti diversi | `DefinitionOfDone` |

`hand_over` è un caso a parte: chi ha la capacità `bus.dispatch` passa una richiesta del CEO a un altro agente senza restarne responsabile.

## 3. Organigramma attuale

```mermaid
graph TB
  CEO((CEO)) --> DIR[dir.generale]
  DIR --> OPS[mgr.operations, bozza]
  DIR --> MKT[mgr.marketing, bozza]
  DIR --> LEAD[sales.lead-setting]
  DIR --> HR[staff.hr]
  DIR --> QUA[staff.quarantena]
  OPS --> CAL[ops.calendario]
  OPS --> DEV[ops.dev]
  MKT --> SOC[mkt.social]
  MKT --> CON[mkt.content]
```

I due manager restano in bozza: servono a fissare permessi e budget dell'area, non eseguono compiti.

## 4. Relazioni laterali
Si dichiarano in `relazioni_laterali`, in entrambi i manifest. Un messaggio non previsto da tutti e due è rifiutato.

## 5. Crescita dell'organizzazione
- **Nuovo agente, squadra o reparto:** lo propone `staff.hr`, lo approva il CEO, lo crea il codice (doc 05 §4).
- **Dividere o accorpare:** il ciclo mensile di miglioramento segnala agenti troppo carichi o quasi inutilizzati. È solo una segnalazione (doc 11, C6).
