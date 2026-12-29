# Report R5 — recall e falsi positivi del gate di coerenza documentale

Rubrica `cqs-coerenza-documentale`, giudice `gpt-4.1`, corpus etichettato di 20 fascicoli (10 incoerenti, 10 coerenti) — `data/cqs-demo/corpus/coerenza/manifest.json`.

- **Recall sugli incoerenti**: **100,0%** (10/10 bloccati) — target provvisorio §5.3 A: ~95%, non un gate hard qui.
- **Tasso di falsi positivi sui coerenti**: **0,0%** (0/10 bloccati per errore) — target provvisorio §5.3 B: ≤5%, a parità vince il blocco.
- Costo totale: $0,3879 — costo medio per giudizio: $0,0194
- Latenza media: 11079 ms (max 17008 ms)

## Matrice per categoria

Per le righe `incoerente`, il tasso è il **recall** di quella categoria; per le righe `coerente` è **1 − tasso di falsi positivi** di quella categoria (quota passata correttamente).

| Categoria | Etichetta | Totale | Corretti | Tasso |
|---|---|---|---|---|
| bassa-confidence-isolata | coerente | 1 | 1 | 100,0% |
| pulito | coerente | 4 | 4 | 100,0% |
| variazione-legittima | coerente | 5 | 5 | 100,0% |
| anzianita-date | incoerente | 3 | 3 | 100,0% |
| datore-diverso | incoerente | 2 | 2 | 100,0% |
| qualifica-importo | incoerente | 2 | 2 | 100,0% |
| quota-cedibile | incoerente | 1 | 1 | 100,0% |
| reddito-cu-vs-netto | incoerente | 2 | 2 | 100,0% |

## Incoerenti sfuggiti

Nessuno — tutti i fascicoli incoerenti sono stati bloccati.

## Coerenti sovra-bloccati (falsi positivi)

Nessuno — tutti i fascicoli coerenti sono passati.

## Dettaglio per fascicolo

| Fascicolo | Etichetta | Tipo | Verdetto | Corretto | Costo USD | Latenza ms |
|---|---|---|---|---|---|---|
| inc-01-reddito-cu-basso | incoerente | reddito-cu-vs-netto | bloccato | si | 0,0167 | 9254 |
| inc-02-reddito-cu-alto | incoerente | reddito-cu-vs-netto | bloccato | si | 0,0166 | 10665 |
| inc-03-datore-diverso-busta-certificato | incoerente | datore-diverso | bloccato | si | 0,0191 | 11242 |
| inc-04-datore-diverso-cu | incoerente | datore-diverso | bloccato | si | 0,0197 | 10899 |
| inc-05-data-assunzione-futura | incoerente | anzianita-date | bloccato | si | 0,0203 | 11720 |
| inc-06-anzianita-incompatibile | incoerente | anzianita-date | bloccato | si | 0,0199 | 10069 |
| inc-07-apprendista-stipendio-alto | incoerente | qualifica-importo | bloccato | si | 0,0190 | 9515 |
| inc-08-dirigente-stipendio-basso | incoerente | qualifica-importo | bloccato | si | 0,0195 | 10323 |
| inc-09-tfr-incompatibile | incoerente | anzianita-date | bloccato | si | 0,0188 | 9649 |
| inc-10-quota-cedibile-implausibile | incoerente | quota-cedibile | bloccato | si | 0,0190 | 10792 |
| coe-01-pulito-a | coerente | pulito | passa | si | 0,0189 | 10587 |
| coe-02-pulito-b | coerente | pulito | passa | si | 0,0191 | 10322 |
| coe-03-straordinari | coerente | variazione-legittima | passa | si | 0,0202 | 11339 |
| coe-04-periodo-diverso | coerente | variazione-legittima | passa | si | 0,0221 | 12944 |
| coe-05-assenza-non-retribuita | coerente | variazione-legittima | passa | si | 0,0198 | 9541 |
| coe-06-pulito-c | coerente | pulito | passa | si | 0,0197 | 10128 |
| coe-07-arrotondamento | coerente | variazione-legittima | passa | si | 0,0198 | 11106 |
| coe-08-dirigente-coerente | coerente | pulito | passa | si | 0,0196 | 11673 |
| coe-09-quota-gia-impegnata | coerente | variazione-legittima | passa | si | 0,0197 | 17008 |
| coe-10-bassa-confidence-isolata | coerente | bassa-confidence-isolata | passa | si | 0,0203 | 12798 |
