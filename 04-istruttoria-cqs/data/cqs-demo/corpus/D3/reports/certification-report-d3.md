# Certificazione immagini — gradino D3

Modello: `gpt-4.1-mini`, via `VisionDocumentExtractor` di produzione. Documenti: 6.
Nessun gate sulle soglie di valore (§5.3 B) — solo misura e report.

## Complessivo — D3

- Documenti: 6, campi totali: 94
- Accuratezza globale: **98,9%**
- Accuratezza campi critici: **100,0%**
- ECE (target §5.3 B ≤ 0.10): **0,099**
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

Nessuna incongruenza cross-documento rilevata su questo gradino (le due estrazioni concordano su tutti i campi condivisi, per ogni severità disponibile).

## Dettaglio per documento

| Variante | Tipo | Severità | Accuratezza | Latenza ms | Nota |
|---|---|---|---|---|---|
| busta-paga-privata-letter-d3-pulita | BustaPaga | pulita | 100% | 11360 |  |
| busta-paga-privata-table-d3-pulita | BustaPaga | pulita | 100% | 9096 |  |
| busta-paga-privata-compact-d3-pulita | BustaPaga | pulita | 100% | 6244 |  |
| certificato-stipendio-privato-d3-pulita | CertificatoStipendioQuotaCedibile | pulita | 94% | 6764 |  |
| obis-m-01-d3-pulita | ObisM | pulita | 100% | 6962 |  |
| certificazione-unica-01-d3-pulita | CertificazioneUnica | pulita | 100% | 6565 |  |
