# render.py e montaggio.json (lezioni 16:9)

`python engine/render.py 2_in_lavorazione/NOME/montaggio.json [--bozza] [--solo-grafiche]`

Tempi in secondi del file sorgente.

```json
{
  "uscita": "3_da_rivedere/L1_v1.mp4",
  "segmenti": [{"in": 15.15, "out": 51.56, "zoom": 1.0, "centro": [0.5, 0.42]}],
  "zoom_salti": 1.12,
  "schermo": {"file": "1_da_montare/schermo.mp4", "offset_s": 3.2},
  "scene_schermo": [{"da": 340.0, "a": 360.0, "layout": "schermo_pip", "zoom": [1.6, 0.5, 0.85]}],
  "grafiche": [{"id": "url", "composizione": "Codice", "layout": "full_pip", "da": 613.0, "a": 720.7, "props": {}}],
  "sottotitoli": {"impressi": false},
  "audio": {"pulizia": true, "lufs": -16},
  "intro": {"composizione": "Sigla", "props": {"durata_s": 4, "titolo": "Titolo"}},
  "outro": {"composizione": "Chiusura", "props": {"durata_s": 4, "testo": "Prossima lezione: Git"}}
}
```

- Nelle proprietà delle grafiche una chiave che finisce in `_src` (es. `appare_src`) è un tempo della sorgente: il motore lo converte, quindi la
  grafica resta agganciata alla parola anche se i tagli cambiano.
- `layout`: `full_pip` (grafica a tutto schermo e persona nel riquadro), `full`, `overlay`. Per lo schermo: `schermo_pip`, `schermo`.

## Cosa fa
1. Genera le grafiche con Remotion, riusando quelle già fatte se le proprietà non sono cambiate.
2. Monta l'audio: dissolvenze di 10 ms, fondo ambiente continuo, pulizia, volume a -16 LUFS, ritardo dei filtri compensato.
3. Monta il video con una sola decodifica, converte da HDR a SDR, applica zoom, schermo e grafiche.
4. Aggiunge sigla e chiusura, codifica in H.264 (NVENC, altrimenti x264), scrive i sottotitoli `.srt` e `render.json` con la mappa dei tempi.
