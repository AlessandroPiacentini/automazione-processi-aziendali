"""Costruisce i segmenti di un piano di montaggio a partire dai tratti da tenere.

Uso (dalla radice del progetto o come job):
    python engine/tools/piano_tagli.py 2_in_lavorazione/PROGETTO

Legge PROGETTO/tagli.json:
{
  "tipo": "breve" | "lezione",          # breve -> verticale.json, lezione -> montaggio.json
  "tieni": [[7.51, 11.13], [16.46, 19.44]],   # tratti da tenere, in secondi della sorgente
  "fissi_out": [60.96],                 # fine esatta di un taglio: non viene estesa (es. parola seguente da escludere)
  "fissi_in": [],                       # inizio esatto di un taglio
  "tagli_fissi": [[111.9, 125.65]],     # parti da togliere sempre, applicate per ultime (vincono su tutto)
  "togli_ok": true,                     # toglie gli "ok"/"ok?" isolati dentro i tratti (consigliato per le lezioni)
  "pausa_max": 0.35,                    # pause più lunghe vengono compresse (breve 0.35, lezione 0.7)
  "pad": 0.12,                          # margine lasciato attorno a una pausa compressa (breve 0.12, lezione 0.18)
  "piano": { ... }                      # (opzionale) chiavi da copiare nel piano: uscita, titolo, correzioni, grafiche...
}
Scrive (o aggiorna, conservando le altre chiavi) verticale.json / montaggio.json con i nuovi "segmenti"
e stampa numero di segmenti e durata.

Regole dei bordi (vedi wiki/motore/problemi-noti.md):
- whisper spesso chiude le parole 0,2-0,4 s prima della fine reale -> la FINE di ogni taglio viene estesa
  sull'audio finché c'è voce: si ferma al primo tratto di 80 ms sotto -66 dB, al massimo 0,40 s;
- l'INIZIO viene anticipato fino a 0,15 s, fermandosi a 40 ms sotto -50 dB;
- i tagli non si sovrappongono mai; "fissi_out"/"fissi_in" (entro 0,5 s) hanno la precedenza.
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from segmenti import costruisci  # noqa: E402


def main():
    prj = Path(sys.argv[1])
    cfg = json.loads((prj / "tagli.json").read_text(encoding="utf-8"))
    breve = cfg.get("tipo", "breve") == "breve"
    W = json.loads((prj / "parole.json").read_text(encoding="utf-8"))
    L = json.loads((prj / "livelli.json").read_text(encoding="utf-8"))
    db, pas = L["db"], L["passo"]

    def lv(x):
        return db[min(len(db) - 1, max(0, int(x / pas)))]

    tieni = [tuple(x) for x in cfg["tieni"]]
    if cfg.get("togli_ok", not breve):
        oks = [(w["s"] - 0.02, w["e"] + 0.02) for w in W if w["w"].strip(" .,?!").lower() == "ok"]
        nuovi = []
        for a, b in tieni:
            parti = [(a, b)]
            for s, e in oks:
                tmp = []
                for x, y in parti:
                    if e <= x or s >= y:
                        tmp.append((x, y))
                    else:
                        if s - x > 0.3:
                            tmp.append((x, s))
                        if y - e > 0.3:
                            tmp.append((e, y))
                parti = tmp
            nuovi += parti
        tieni = nuovi

    seg = costruisci(str(prj), tieni, pausa_max=cfg.get("pausa_max", 0.35 if breve else 0.7),
                     pad=cfg.get("pad", 0.12 if breve else 0.18))

    def fine(x, lim=0.40):
        k = quiet = 0
        while k * pas <= lim:
            if lv(x + k * pas) < -66:
                quiet += 1
                if quiet >= 4:
                    return round(x + (k - 3) * pas + 0.05, 3)
            else:
                quiet = 0
            k += 1
        return round(x + lim, 3)

    def inizio(x, lim=0.15):
        k = quiet = 0
        while k * pas <= lim:
            if lv(x - k * pas) < -50:
                quiet += 1
                if quiet >= 2:
                    return round(x - (k - 1) * pas - 0.02, 3)
            else:
                quiet = 0
            k += 1
        return round(x - lim, 3)

    for s in seg:
        s["out"] = fine(s["out"])
        s["in"] = inizio(s["in"])
    for f in cfg.get("fissi_out", []):
        for s in seg:
            if abs(s["out"] - f) < 0.5:
                s["out"] = f
    for f in cfg.get("fissi_in", []):
        for s in seg:
            if abs(s["in"] - f) < 0.5:
                s["in"] = f
    for i in range(len(seg) - 1):
        if seg[i]["out"] > seg[i + 1]["in"]:
            seg[i]["out"] = seg[i + 1]["in"]

    # "tagli_fissi": [[da, a], ...] = parti da togliere SEMPRE (retake, "taglia questa parte"...).
    # Applicati per ultimi: nessuna estensione sull'audio o fusione di segmenti può farle rientrare.
    for a, b in cfg.get("tagli_fissi", []):
        nuovi = []
        for x in seg:
            if x["out"] <= a or x["in"] >= b:
                nuovi.append(x)
                continue
            if x["in"] < a - 0.15:
                nuovi.append({**x, "out": a})
            if x["out"] > b + 0.15:
                nuovi.append({**x, "in": b})
        seg = nuovi

    nome = "verticale.json" if breve else "montaggio.json"
    p = prj / nome
    piano = json.loads(p.read_text(encoding="utf-8")) if p.exists() else {}
    piano.update(cfg.get("piano", {}))
    piano["segmenti"] = seg
    p.write_text(json.dumps(piano, ensure_ascii=False, indent=1), encoding="utf-8")
    print(f"{nome}: {len(seg)} segmenti, {sum(s['out'] - s['in'] for s in seg):.1f} s")


if __name__ == "__main__":
    main()
