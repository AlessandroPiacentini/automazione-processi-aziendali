# 10 — Consumi e budget

**Regola di base:** i token si spendono solo dove serve giudizio. Il resto lo fa il codice.

## 1. Come si riducono i consumi
| Leva | Come |
|---|---|
| Instradamento | Risposte, comandi e `@agente` non consumano token. Gli altri messaggi passano dal direttore, che ha un costo |
| Modello per agente | Si sceglie nel manifest; quarantena e classificatore usano un modello piccolo |
| Sessioni corte | Una per compito, ripresa solo nella stessa conversazione |
| Meno strumenti | Ogni agente carica solo quelli del manifest |
| Lavoro deterministico | Orari, riepiloghi, build, test e controlli sono codice |
| Istruzioni stabili in testa | La parte comune precede quella variabile, così la cache del modello può riusarla |
| Limiti | Numero di turni e durata massima per compito |

Eccezione: un agente che usa un connettore dell'account carica anche gli altri connettori, con un contesto iniziale più grande ([ADR-011](adr/ADR-011-connettori-dell-account-per-gli-agenti-che-li-dichiarano.md)).

## 2. Budget
- Ogni agente ha un tetto di token al giorno (`budget.token_giorno`), nel fuso orario del CEO.
- Contano i token in ingresso, in uscita e quelli scritti in cache. Quelli letti dalla cache sono contati a parte.
- Il consumo arriva dallo stream di Claude Code, non da una stima.
- La somma dei tetti dei riporti non supera quello del responsabile (ORG-5).
- Raggiunto il tetto, il turno in corso si interrompe, i nuovi compiti slittano di un'ora e il CEO riceve un solo avviso al giorno.
- `/budget calibra` propone tetti basati sull'uso: 95° percentile per 1,5, con almeno 5 giorni di dati e un minimo di 50.000 token.

Non realizzati: avvisi prima del limite, passaggio automatico a un modello più potente, precedenza in base a `priorita`.

## 3. Esecuzioni contemporanee
Un agente esegue un turno alla volta. In totale ne girano due insieme (`MaxConcurrentTurns`), più un posto riservato al tenant `personale`: un reparto occupato non blocca le richieste del CEO.

## 4. Tetti attuali
Sono nei manifest in [`workforce/agents/personale/`](../../workforce/agents/personale). Sono punti di partenza, non valori ottimizzati.

## 5. Consultazione
`/budget` mostra i consumi del giorno; i riepiloghi riportano i token usati.
