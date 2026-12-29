# Report R6 — misura estrazione su corpus realistico (215 documenti × 3 rese)

Corpus: `data/cqs-demo/corpus/realistico/cqs-corpus/` — 25 fascicoli, 215 documenti, 645 estrazioni con `gpt-4.1-mini`.

- Accuratezza globale campi **obbligatori**: **91,1%**
- Accuratezza globale tutti i campi: **87,6%**
- Copertura (campo non nullo estratto): 89,5%
- ECE (calibrazione confidence): **0,035**
- Tasso HIL sui campi estratti (confidence < 0,7): 4,0%
- Documenti rifiutati dal gate qualità: 44 / 645
- Documenti rifiutati per altra causa: 0
- Costo totale (gpt-4.1-mini): $0,8090
- Latenza media: 6882 ms (max 36553 ms)

## Per resa

| Resa | Documenti | Acc. obbligatori | Acc. tutti | Copertura | ECE | Tasso HIL | Rifiutati | Costo USD |
|---|---|---|---|---|---|---|---|---|
| foto | 215 | 75,8% | 70,9% | 74,5% | 0,051 | 5,6% | 44 | 0,2741 |
| pulito | 215 | 99,6% | 97,3% | 97,6% | 0,049 | 2,7% | 0 | 0,1854 |
| scan | 215 | 98,0% | 94,5% | 96,4% | 0,053 | 4,0% | 0 | 0,3495 |

## Per tipo documento

| Tipo | Documenti | Acc. obbligatori | Acc. tutti | Copertura | ECE | Tasso HIL | Rifiutati |
|---|---|---|---|---|---|---|---|
| AllegatoB1Noipa | 21 | 95,2% | 95,2% | 95,2% | 0,044 | 0,0% | 1 |
| AttoCessioneBenestare | 75 | 98,0% | 92,9% | 98,4% | 0,019 | 1,7% | 1 |
| BustaPaga | 33 | 84,8% | 83,1% | 84,7% | 0,027 | 0,2% | 5 |
| CertificatoStipendioQuotaCedibile | 33 | 89,2% | 83,5% | 89,4% | 0,021 | 1,7% | 3 |
| CertificazioneUnica | 66 | 87,1% | 87,0% | 88,3% | 0,082 | 8,6% | 3 |
| CodiceFiscale | 75 | 99,6% | 99,1% | 100,0% | 0,016 | 0,2% | 0 |
| ComunicazioneCedibilitaInps | 21 | 91,7% | 95,6% | 58,6% | 0,403 | 39,2% | 1 |
| DocumentoIdentita | 75 | 90,9% | 92,0% | 93,3% | 0,013 | 1,0% | 5 |
| EstrattoConto | 75 | 90,0% | 83,1% | 93,3% | 0,022 | 2,6% | 5 |
| ObisM | 21 | 89,3% | 87,9% | 90,1% | 0,016 | 0,4% | 2 |
| PolizzaVitaImpiego | 75 | 82,2% | 83,1% | 84,0% | 0,025 | 0,0% | 12 |
| Secci | 75 | 91,4% | 82,0% | 88,4% | 0,100 | 4,5% | 6 |

## Documenti rifiutati (gate qualità o altro)

| Fascicolo | Tipo | Resa | Gate qualità | Motivo |
|---|---|---|---|---|
| 01-pensionato-pulito-mezzetta | DocumentoIdentita | foto | si | Documento '01-pensionato-pulito-mezzetta:DocumentoIdentita:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 12,0°, massimo 6,5°)). |
| 01-pensionato-pulito-mezzetta | Secci | foto | si | Documento '01-pensionato-pulito-mezzetta:Secci:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 01-pensionato-pulito-mezzetta | PolizzaVitaImpiego | foto | si | Documento '01-pensionato-pulito-mezzetta:PolizzaVitaImpiego:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 02-pensionato-pulito-versace | DocumentoIdentita | foto | si | Documento '02-pensionato-pulito-versace:DocumentoIdentita:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 02-pensionato-pulito-versace | ObisM | foto | si | Documento '02-pensionato-pulito-versace:ObisM:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 12,0°, massimo 6,5°)). |
| 03-pensionato-pulito-bottigliero | Secci | foto | si | Documento '03-pensionato-pulito-bottigliero:Secci:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 03-pensionato-pulito-bottigliero | PolizzaVitaImpiego | foto | si | Documento '03-pensionato-pulito-bottigliero:PolizzaVitaImpiego:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 7,0°, massimo 6,5°)). |
| 04-pensionato-quota-satura-amato | DocumentoIdentita | foto | si | Documento '04-pensionato-quota-satura-amato:DocumentoIdentita:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 12,0°, massimo 6,5°)). |
| 04-pensionato-quota-satura-amato | Secci | foto | si | Documento '04-pensionato-quota-satura-amato:Secci:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 05-pensionato-incoerenza-cu-busta-gremese | EstrattoConto | foto | si | Documento '05-pensionato-incoerenza-cu-busta-gremese:EstrattoConto:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 12,0°, massimo 6,5°)). |
| 07-pensionato-bassa-qualita-lupo | ObisM | foto | si | Documento '07-pensionato-bassa-qualita-lupo:ObisM:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -11,0°, massimo 6,5°)). |
| 07-pensionato-bassa-qualita-lupo | ComunicazioneCedibilitaInps | foto | si | Documento '07-pensionato-bassa-qualita-lupo:ComunicazioneCedibilitaInps:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 08-statale-pulito-pacillo | EstrattoConto | foto | si | Documento '08-statale-pulito-pacillo:EstrattoConto:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 09-statale-pulito-vismara | DocumentoIdentita | foto | si | Documento '09-statale-pulito-vismara:DocumentoIdentita:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 09-statale-pulito-vismara | CertificazioneUnica | foto | si | Documento '09-statale-pulito-vismara:CertificazioneUnica:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 09-statale-pulito-vismara | PolizzaVitaImpiego | foto | si | Documento '09-statale-pulito-vismara:PolizzaVitaImpiego:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 11-statale-quota-satura-trapani | CertificazioneUnica | foto | si | Documento '11-statale-quota-satura-trapani:CertificazioneUnica:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 13-statale-doc-mancante-sonnino | PolizzaVitaImpiego | foto | si | Documento '13-statale-doc-mancante-sonnino:PolizzaVitaImpiego:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 14-statale-bassa-qualita-verga | AllegatoB1Noipa | foto | si | Documento '14-statale-bassa-qualita-verga:AllegatoB1Noipa:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -10,5°, massimo 6,5°)). |
| 14-statale-bassa-qualita-verga | EstrattoConto | foto | si | Documento '14-statale-bassa-qualita-verga:EstrattoConto:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 14-statale-bassa-qualita-verga | PolizzaVitaImpiego | foto | si | Documento '14-statale-bassa-qualita-verga:PolizzaVitaImpiego:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 15-privato-pulito-soderini | CertificatoStipendioQuotaCedibile | foto | si | Documento '15-privato-pulito-soderini:CertificatoStipendioQuotaCedibile:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 16-privato-pulito-almagià | BustaPaga | foto | si | Documento '16-privato-pulito-almagià:BustaPaga:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 7,5°, massimo 6,5°)). |
| 16-privato-pulito-almagià | PolizzaVitaImpiego | foto | si | Documento '16-privato-pulito-almagià:PolizzaVitaImpiego:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 12,0°, massimo 6,5°)). |
| 17-privato-pulito-stein | BustaPaga | foto | si | Documento '17-privato-pulito-stein:BustaPaga:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -9,5°, massimo 6,5°)). |
| 19-privato-incoerenza-cu-busta-mercalli | Secci | foto | si | Documento '19-privato-incoerenza-cu-busta-mercalli:Secci:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 12,0°, massimo 6,5°)). |
| 19-privato-incoerenza-cu-busta-mercalli | PolizzaVitaImpiego | foto | si | Documento '19-privato-incoerenza-cu-busta-mercalli:PolizzaVitaImpiego:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -7,5°, massimo 6,5°)). |
| 20-privato-doc-mancante-sandi | BustaPaga | foto | si | Documento '20-privato-doc-mancante-sandi:BustaPaga:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 12,0°, massimo 6,5°)). |
| 20-privato-doc-mancante-sandi | PolizzaVitaImpiego | foto | si | Documento '20-privato-doc-mancante-sandi:PolizzaVitaImpiego:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 21-privato-bassa-qualita-innocenti | BustaPaga | foto | si | Documento '21-privato-bassa-qualita-innocenti:BustaPaga:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 12,0°, massimo 6,5°)). |
| 21-privato-bassa-qualita-innocenti | CertificatoStipendioQuotaCedibile | foto | si | Documento '21-privato-bassa-qualita-innocenti:CertificatoStipendioQuotaCedibile:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 7,0°, massimo 6,5°)). |
| 21-privato-bassa-qualita-innocenti | EstrattoConto | foto | si | Documento '21-privato-bassa-qualita-innocenti:EstrattoConto:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 21-privato-bassa-qualita-innocenti | PolizzaVitaImpiego | foto | si | Documento '21-privato-bassa-qualita-innocenti:PolizzaVitaImpiego:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 22-privato-incoerenza-datore-mazzanti | CertificazioneUnica | foto | si | Documento '22-privato-incoerenza-datore-mazzanti:CertificazioneUnica:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 22-privato-incoerenza-datore-mazzanti | PolizzaVitaImpiego | foto | si | Documento '22-privato-incoerenza-datore-mazzanti:PolizzaVitaImpiego:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -11,5°, massimo 6,5°)). |
| 23-privato-incoerenza-qualifica-rubbia | DocumentoIdentita | foto | si | Documento '23-privato-incoerenza-qualifica-rubbia:DocumentoIdentita:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 23-privato-incoerenza-qualifica-rubbia | EstrattoConto | foto | si | Documento '23-privato-incoerenza-qualifica-rubbia:EstrattoConto:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 23-privato-incoerenza-qualifica-rubbia | AttoCessioneBenestare | foto | si | Documento '23-privato-incoerenza-qualifica-rubbia:AttoCessioneBenestare:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 12,0°, massimo 6,5°)). |
| 23-privato-incoerenza-qualifica-rubbia | PolizzaVitaImpiego | foto | si | Documento '23-privato-incoerenza-qualifica-rubbia:PolizzaVitaImpiego:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 9,5°, massimo 6,5°)). |
| 24-privato-incoerenza-anzianita-tfr-franzese | BustaPaga | foto | si | Documento '24-privato-incoerenza-anzianita-tfr-franzese:BustaPaga:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 12,0°, massimo 6,5°)). |
| 24-privato-incoerenza-anzianita-tfr-franzese | CertificatoStipendioQuotaCedibile | foto | si | Documento '24-privato-incoerenza-anzianita-tfr-franzese:CertificatoStipendioQuotaCedibile:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 12,0°, massimo 6,5°)). |
| 24-privato-incoerenza-anzianita-tfr-franzese | Secci | foto | si | Documento '24-privato-incoerenza-anzianita-tfr-franzese:Secci:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |
| 25-privato-pep-ostinelli | Secci | foto | si | Documento '25-privato-pep-ostinelli:Secci:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -11,5°, massimo 6,5°)). |
| 25-privato-pep-ostinelli | PolizzaVitaImpiego | foto | si | Documento '25-privato-pep-ostinelli:PolizzaVitaImpiego:foto:gpt-4.1-mini' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata -12,0°, massimo 6,5°)). |

## A/B `gpt-4.1` vs `gpt-4.1-mini` — documenti difficili, resa foto

Ambito: `BustaPaga`/`ObisM`/`CertificatoStipendioQuotaCedibile`, 29 documenti, resa `.foto.jpg` (la più difficile).

| Modello | Acc. obbligatori | Acc. tutti | ECE | Costo USD | Latenza media ms |
|---|---|---|---|---|---|
| gpt-4.1 | 64,3% | 56,5% | 0,106 | 0,1600 | 4699 |
| gpt-4.1-mini (stessi documenti) | 63,2% | 58,8% | 0,004 | n/d | n/d |

