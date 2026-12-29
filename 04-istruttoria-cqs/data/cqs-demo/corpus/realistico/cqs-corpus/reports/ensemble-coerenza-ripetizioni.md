# Report — robustezza del gate di coerenza (ensemble su ripetizioni reali)

`docs/plans/cqs-task-giudice-robusto.md`. Ensemble N=3, modalità **AnyOf**, giudice `gpt-4.1`, 10 ripetizioni per fascicolo, 4 fascicoli incoerenti + 9 fascicoli puliti del corpus realistico.

- **Recall complessivo (incoerenti gated)**: **100,0%** — target ≥95%.
- **Falsi positivi complessivi (puliti bloccati)**: **4,4%** — target ≤5%.
- Costo totale: $12,0500 — costo medio per giudizio ensemble (3 chiamate): $0,0927
- Token medi per giudizio ensemble: 29061 input + 4321 output — ~11127 token per singola chiamata al giudice (3 per giudizio).
- Latenza media per giudizio ensemble: 14537 ms (max 108852 ms) — esclude l'attesa del limitatore TPM tra una ripetizione e l'altra.
- Avvisi di rate limit (HTTP 429) osservati durante la misura: **1** — con lo spaziamento a finestra TPM applicato qui, atteso vicino a zero.

## Recall per fascicolo incoerente

| Fascicolo | Criterio | Gate/Ripetizioni | Recall |
|---|---|---|---|
| 05-pensionato-incoerenza-cu-busta-gremese | coerenza-reddito (pensionato, OBIS/M vs CU) | 10/10 | 100,0% |
| 22-privato-incoerenza-datore-mazzanti | datore-incoerente | 10/10 | 100,0% |
| 23-privato-incoerenza-qualifica-rubbia | qualifica-importo-incoerente | 10/10 | 100,0% |
| 24-privato-incoerenza-anzianita-tfr-franzese | anzianita-tfr-incoerente | 10/10 | 100,0% |

## Falsi positivi per fascicolo pulito

| Fascicolo | Bloccati/Ripetizioni | Tasso FP |
|---|---|---|
| 01-pensionato-pulito-mezzetta | 4/10 | 40,0% |
| 02-pensionato-pulito-versace | 0/10 | 0,0% |
| 03-pensionato-pulito-bottigliero | 0/10 | 0,0% |
| 08-statale-pulito-pacillo | 0/10 | 0,0% |
| 09-statale-pulito-vismara | 0/10 | 0,0% |
| 10-statale-pulito-pezzali | 0/10 | 0,0% |
| 15-privato-pulito-soderini | 0/10 | 0,0% |
| 16-privato-pulito-almagià | 0/10 | 0,0% |
| 17-privato-pulito-stein | 0/10 | 0,0% |

