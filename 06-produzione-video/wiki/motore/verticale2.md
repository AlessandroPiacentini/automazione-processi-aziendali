# verticale2.py e verticale2.json (video 9:16)

```
python engine/verticale2.py 2_in_lavorazione/NOME/verticale2.json
    --bozza         codifica veloce, metà risoluzione
    --solo-camera   solo tagli e audio
    --solo-props    rifà solo la grafica
```

1. ffmpeg taglia la ripresa, converte da HDR a SDR e porta l'audio a -14 LUFS.
2. I tempi delle parole vengono riportati sul video montato.
3. Remotion disegna titolo, sottotitoli e schede; l'audio viene rimesso senza ricodifica.

Tempi in secondi del video montato, tranne `segmenti` (secondi della sorgente). Con `"tempi_sorgente": true` sono tutti della sorgente.

| Chiave | Forma | Note |
|---|---|---|
| `segmenti` | `[{in, out}]` | Tratti da tenere |
| `layout` | `"split"` o `"pieno"` | split: schede sopra, persona sotto |
| `crop_y`, `volto_y`, `camera_zoom` | numeri | Inquadratura |
| `titolo` | `{testo, evidenzia[], a_s}` | Riquadro dal primo fotogramma fino ad `a_s` |
| `evidenzia` | `[parole]` | Parole colorate nei sottotitoli |
| `correzioni` | `{"sentito": "giusto"}` | Correzioni dei sottotitoli |
| `ritocchi_parole`, `parole_da_nascondere` | liste | Correzioni dei tempi, parole da non mostrare |
| `sopra` | `[{da, a, tipo, props}]` | Schede, una ogni 2-4 secondi |
| `punch` | `[{da, a, scala}]` | Zoom breve sulle frasi chiave |
| `cta` | `{parola, testo?, da?}` | Invito finale |
| `contatore_capitolo` | `"1/3"` o `[{testo, da}]` | Per i video a elenco |

Schede principali: `parola`, `punti`, `contatore`, `chat`, `terminale`, `codice`, `confronto`, `immagine`, `clip`. L'elenco completo con le proprietà è in
[`schede.tsx`](../../motion/src/geco/verticale/schede.tsx) e [`tipi.ts`](../../motion/src/geco/verticale/tipi.ts).

```json
{
  "uscita": "3_da_rivedere/prompt_v1.mp4",
  "segmenti": [{"in": 2.0, "out": 12.0}, {"in": 15.0, "out": 27.0}],
  "layout": "split",
  "titolo": {"testo": "Il prompt che uso ogni giorno", "evidenzia": ["prompt"], "a_s": 2.4},
  "correzioni": {"CiaGPT": "ChatGPT"},
  "sopra": [
    {"da": 0, "a": 2.4, "tipo": "parola", "props": {"testo": "PROMPT"}},
    {"da": 2.4, "a": 5.0, "tipo": "punti", "props": {"titolo": "3 passi", "punti": ["Contesto", "Obiettivo", "Formato"], "numerati": true}}
  ],
  "cta": {"parola": "PROMPT"}
}
```
