"""Aggiunge al piano segmenti senza parlato (es. schermo che mostra il risultato) e riordina.
Uso: aggiungi_pause.py montaggio.json pause.json"""
import json, sys
m = json.load(open(sys.argv[1], encoding="utf-8")); P = json.load(open(sys.argv[2]))
seg = m["segmenti"]
for a, b in P:
    for s in seg:  # niente sovrapposizioni con i segmenti parlati
        if s["in"] < b and s["out"] > a:
            if s["in"] <= a: a = max(a, s["out"] + 0.05)
            else: b = min(b, s["in"] - 0.05)
    if b - a > 0.5: seg.append({"in": round(a, 3), "out": round(b, 3), "zoom": 1.0})
m["segmenti"] = sorted(seg, key=lambda s: s["in"])
json.dump(m, open(sys.argv[1], "w", encoding="utf-8"), ensure_ascii=False, indent=1); print("segmenti", len(seg))
