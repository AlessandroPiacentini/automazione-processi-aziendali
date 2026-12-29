# Spike immagini — estrazione vision su foto degradate

**Segnale grezzo, non una certificazione** (vedi commento XML della classe test).
Modello: `gpt-4.1-mini`. Usa `VisionDocumentExtractor` reale (R4), stessa confidence
composita e stessi fallimenti rumorosi (G5) del percorso testo.

## Soglia di sicurezza A sul percorso difficile (R3, §5.3)

- Accuratezza globale: 39,0%
- ECE (calibrazione confidence, target §5.3 B ≤ 0.10): **0,032**
- Campi critici sbagliati dal modello: 10
- Tasso di intercettazione critici errati (obiettivo §5.3 A: ~100%): **0,0%** (0/10)
- Campi totali marcati «Da verificare» (HIL) su questo run: 0 — da tenere d'occhio: troppi azzerano il ROI (§5.3, tensione sicurezza/valore).

**Critici sbagliati E NON intercettati (sicuri-e-sbagliati — il caso da evitare):**
- `CodiceFiscale`: atteso `RSSMRA80A01H501U`, ottenuto ``, confidence 0,00
- `NettoMensile`: atteso `1650.00`, ottenuto ``, confidence 0,00
- `CessioniODelegheInCorso`: atteso `0.00`, ottenuto ``, confidence 0,00
- `CodiceFiscale`: atteso `BNCNNA60A41H501N`, ottenuto ``, confidence 0,00
- `NettoMensile`: atteso `950.00`, ottenuto ``, confidence 0,00
- `QuotaCedibile`: atteso `190.00`, ottenuto ``, confidence 0,00

## Dettaglio per documento

| Variante | Tipo | Severità | Accuratezza | Campi | Latenza ms | Nota |
|---|---|---|---|---|---|---|
| busta-paga-privata-leggera | BustaPaga | leggera | 100% | 17 | 5645 |  |
| busta-paga-privata-media | BustaPaga | media | 0% | 17 | 55 | Documento 'busta-paga-privata-media' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 7,5°, massimo 6,5°)). |
| busta-paga-privata-forte | BustaPaga | forte | 0% | 17 | 64 | Documento 'busta-paga-privata-forte' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 9,0°, massimo 6,5°)). |
| obis-m-leggera | ObisM | leggera | 100% | 13 | 6353 |  |
| obis-m-forte | ObisM | forte | 0% | 13 | 93 | Documento 'obis-m-forte' illeggibile: qualità insufficiente, ricaricare una scansione/foto più nitida (inclinazione eccessiva (stimata 9,0°, massimo 6,5°)). |
