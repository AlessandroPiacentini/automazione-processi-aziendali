"""Costruisce i segmenti: aggancia i bordi ai minimi di livello vicino ai tempi indicati e comprime le pause lunghe."""
import json

def costruisci(prj, keep, pausa_max=0.8, pad=0.2):
    L = json.load(open(f"{prj}/livelli.json")); db = L["db"]; p = L["passo"]
    sil = [(s["da"], s["a"]) for s in json.load(open(f"{prj}/analisi.json"))["silenzi"] if s["a"] - s["da"] > pausa_max]
    lv = lambda t: db[min(len(db) - 1, max(0, int(t / p)))]
    def snap_in(t):
        c = [t - k * p for k in range(0, 11)]           # fino a 0,2 s prima
        q = [x for x in c if lv(x) < -45]
        return round(q[0] if q else min(c, key=lv), 3)
    def snap_out(t):
        c = [t + k * p for k in range(0, 13)]           # fino a 0,24 s dopo
        q = [x for x in c if lv(x) < -45]
        return round(q[0] if q else min(c, key=lv), 3)
    seg = []
    for a, b in keep:
        a, b = snap_in(a), snap_out(b)
        cur = a
        for s, e in sil:
            if s > cur + 0.3 and e < b - 0.3:
                seg.append((cur, round(s + pad, 3))); cur = round(e - pad, 3)
        seg.append((cur, b))
    return [{"in": x, "out": y} for x, y in seg if y - x > 0.25]
