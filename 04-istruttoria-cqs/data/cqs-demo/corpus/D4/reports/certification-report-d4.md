# Certificazione immagini — gradino D4

Modello: `gpt-4.1-mini`, via `VisionDocumentExtractor` di produzione. Documenti: 18.
Nessun gate sulle soglie di valore (§5.3 B) — solo misura e report.

## Complessivo — D4

- Documenti: 18, campi totali: 282
- Accuratezza globale: **77,3%**
- Accuratezza campi critici: **75,0%**
- ECE (target §5.3 B ≤ 0.10): **0,154**
- Campi critici sbagliati: 12
- Tasso di intercettazione critici errati (obiettivo §5.3 A: ~100%): **41,7%** (5/12)
- Campi totali marcati «Da verificare» (HIL): 35 su 282 — tenere d'occhio l'over-blocking.

  **Critici sbagliati E non intercettati:**
  - `NettoMensile`: atteso `1650.00`, ottenuto `1300.00`, confidence 0,90
  - `CessioniODelegheInCorso`: atteso `0.00`, ottenuto `200.00`, confidence 0,80
  - `NettoMensile`: atteso `1650.00`, ottenuto `1700.00`, confidence 0,90
  - `NettoMensile`: atteso `1650.00`, ottenuto `1659.00`, confidence 0,90
  - `NettoMensile`: atteso `1650.00`, ottenuto `1500.00`, confidence 0,80
  - `QuotaCedibile`: atteso `190.00`, ottenuto `400.00`, confidence 0,90

## Severità: forte

- Documenti: 6, campi totali: 94
- Accuratezza globale: **38,3%**
- Accuratezza campi critici: **31,2%**
- ECE (target §5.3 B ≤ 0.10): **0,320**
- Campi critici sbagliati: 11
- Tasso di intercettazione critici errati (obiettivo §5.3 A: ~100%): **45,5%** (5/11)
- Campi totali marcati «Da verificare» (HIL): 25 su 94 — tenere d'occhio l'over-blocking.

  **Critici sbagliati E non intercettati:**
  - `NettoMensile`: atteso `1650.00`, ottenuto `1300.00`, confidence 0,90
  - `CessioniODelegheInCorso`: atteso `0.00`, ottenuto `200.00`, confidence 0,80
  - `NettoMensile`: atteso `1650.00`, ottenuto `1700.00`, confidence 0,90
  - `NettoMensile`: atteso `1650.00`, ottenuto `1500.00`, confidence 0,80
  - `QuotaCedibile`: atteso `190.00`, ottenuto `400.00`, confidence 0,90

## Severità: leggera

- Documenti: 6, campi totali: 94
- Accuratezza globale: **97,9%**
- Accuratezza campi critici: **93,8%**
- ECE (target §5.3 B ≤ 0.10): **0,132**
- Campi critici sbagliati: 1
- Tasso di intercettazione critici errati (obiettivo §5.3 A: ~100%): **0,0%** (0/1)
- Campi totali marcati «Da verificare» (HIL): 5 su 94 — tenere d'occhio l'over-blocking.

  **Critici sbagliati E non intercettati:**
  - `NettoMensile`: atteso `1650.00`, ottenuto `1659.00`, confidence 0,90

## Severità: media

- Documenti: 6, campi totali: 94
- Accuratezza globale: **95,7%**
- Accuratezza campi critici: **100,0%**
- ECE (target §5.3 B ≤ 0.10): **0,138**
- Campi critici sbagliati: 0
- Tasso di intercettazione critici errati: n/d (nessun campo critico sbagliato)
- Campi totali marcati «Da verificare» (HIL): 5 su 94 — tenere d'occhio l'over-blocking.

## Simulazione accordo cross-documento (busta paga vs certificato di stipendio)

Il resto di questo report misura **solo** `FieldFormatValidator` (checksum/plausibilità
di formato): ogni immagine è estratta come documento isolato, nessuna pratica
multi-documento assemblata, quindi `CrossDocumentReconciler` (il terzo segnale della
confidence composita, R3 §4.3 punto 3) non viene mai esercitato sopra. Questa sezione
colma il buco riusando i campi già estratti (nessuna chiamata aggiuntiva al modello):
applica il `CrossDocumentReconciler` **reale** a coppie busta-paga-privata-letter /
certificato-stipendio-privato della stessa severità (stessa persona, stessi valori
attesi per costruzione) sui campi condivisi (`NettoMensile`, `CessioniODelegheInCorso`,
`TfrMaturato`).

| Severità | Campo | Documento 1 | Valore 1 | Documento 2 | Valore 2 | Scostamento |
|---|---|---|---|---|---|---|
| forte | NettoMensile | busta-paga-privata-letter-d4-forte | 1300.00 | certificato-stipendio-privato-d4-forte | 1500.00 | 15,4% |
| forte | CessioniODelegheInCorso | busta-paga-privata-letter-d4-forte | 200.00 | certificato-stipendio-privato-d4-forte | 0.00 | 100,0% |
| forte | TfrMaturato | busta-paga-privata-letter-d4-forte | 1800.00 | certificato-stipendio-privato-d4-forte | 8000.00 | 344,4% |

**3 incongruenza/e cross-documento rilevata/e** — in una pratica reale (via `EstraiDocumentoTool`) entrambi i campi coinvolti verrebbero marcati "Da verificare" e la sospensione richiesta, indipendentemente da quanto l'estrattore si dichiari sicuro (verificato deterministicamente in `EstraiDocumentoToolTests`).

## Dettaglio per documento

| Variante | Tipo | Severità | Accuratezza | Latenza ms | Nota |
|---|---|---|---|---|---|
| busta-paga-privata-letter-d4-leggera | BustaPaga | leggera | 100% | 7050 |  |
| busta-paga-privata-letter-d4-media | BustaPaga | media | 100% | 6756 |  |
| busta-paga-privata-letter-d4-forte | BustaPaga | forte | 41% | 9729 |  |
| busta-paga-privata-table-d4-leggera | BustaPaga | leggera | 100% | 6653 |  |
| busta-paga-privata-table-d4-media | BustaPaga | media | 100% | 7149 |  |
| busta-paga-privata-table-d4-forte | BustaPaga | forte | 47% | 12248 |  |
| busta-paga-privata-compact-d4-leggera | BustaPaga | leggera | 100% | 10848 |  |
| busta-paga-privata-compact-d4-media | BustaPaga | media | 88% | 6615 |  |
| busta-paga-privata-compact-d4-forte | BustaPaga | forte | 6% | 9307 |  |
| certificato-stipendio-privato-d4-leggera | CertificatoStipendioQuotaCedibile | leggera | 89% | 10102 |  |
| certificato-stipendio-privato-d4-media | CertificatoStipendioQuotaCedibile | media | 94% | 7888 |  |
| certificato-stipendio-privato-d4-forte | CertificatoStipendioQuotaCedibile | forte | 56% | 6795 |  |
| obis-m-01-d4-leggera | ObisM | leggera | 100% | 6759 |  |
| obis-m-01-d4-media | ObisM | media | 92% | 6039 |  |
| obis-m-01-d4-forte | ObisM | forte | 31% | 7885 |  |
| certificazione-unica-01-d4-leggera | CertificazioneUnica | leggera | 100% | 5321 |  |
| certificazione-unica-01-d4-media | CertificazioneUnica | media | 100% | 5631 |  |
| certificazione-unica-01-d4-forte | CertificazioneUnica | forte | 50% | 6963 |  |
