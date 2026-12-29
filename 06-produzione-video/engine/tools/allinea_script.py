"""Allinea un progetto allo script: per ogni frase dello script sceglie l'ULTIMA ripresa completa
(chi registra, se sbaglia, ripete la frase intera) e produce i segmenti da tenere.
Uso: python allinea_script.py PROGETTO SCRIPT.txt [--soglia 0.72] [--max-avanti 240]
Scrive PROGETTO/script_match.json e script_match.md (frasi trovate/mancanti, riprese scartate)."""
import json, re, sys, unicodedata
from difflib import SequenceMatcher
from pathlib import Path

def norm(t):
    t = unicodedata.normalize("NFKD", t.lower())
    t = "".join(c for c in t if not unicodedata.combining(c))
    t = t.replace("'", " ").replace("’", " ")
    return re.findall(r"[a-z0-9]+", t)

def frasi_script(txt):
    out = []
    for l in txt.splitlines():
        l = l.strip()
        if not l or l.startswith("[") or l.isupper() or l.startswith(("Gancio B", "Testo sullo schermo", "#")):
            continue
        l = re.sub(r"^(Gancio A|Chiusura|Corpo):\s*", "", l)
        w = norm(l)
        if len(w) >= 2:
            out.append({"testo": l, "w": w})
    return out

def main():
    prj = Path(sys.argv[1]); script = Path(sys.argv[2])
    soglia = float(sys.argv[sys.argv.index("--soglia") + 1]) if "--soglia" in sys.argv else 0.72
    avanti = float(sys.argv[sys.argv.index("--max-avanti") + 1]) if "--max-avanti" in sys.argv else 240
    W = json.load(open(prj / "parole.json", encoding="utf-8"))
    tw = [norm(w["w"]) for w in W]
    flat, idx = [], []
    for i, t in enumerate(tw):
        for x in t:
            flat.append(x); idx.append(i)
    F = frasi_script(script.read_text(encoding="utf-8"))

    def candidati(f, da_t):
        L = len(f["w"]); res = []
        j0 = next((k for k, i in enumerate(idx) if W[i]["s"] >= da_t), len(flat))
        k = j0
        while k < len(flat) and W[idx[k]]["s"] < da_t + avanti:
            if flat[k] in f["w"][:3]:
                best = None
                for d in (-2, -1, 0, 1, 2):
                    seg = flat[k:k + L + d]
                    if not seg: continue
                    r = SequenceMatcher(None, f["w"], seg, autojunk=False).ratio()
                    if best is None or r > best[0]: best = (r, k, k + L + d - 1)
                if best and best[0] >= soglia * 0.85:
                    res.append(best)
            k += 1
        # tieni il migliore per ogni zona (evita duplicati sovrapposti)
        res.sort(key=lambda x: (x[1], -x[0])); dedup = []
        for r in res:
            if dedup and r[1] <= dedup[-1][2]:
                if r[0] > dedup[-1][0]: dedup[-1] = r
            else: dedup.append(r)
        return dedup

    scelte, t = [], 0.0
    for n, f in enumerate(F):
        c = candidati(f, t)
        buoni = [x for x in c if x[0] >= soglia]
        if not buoni:
            scelte.append({"n": n, "testo": f["testo"], "trovata": False, "migliore": round(c[0][0], 2) if c else 0}); continue
        # confine: prima ripresa buona della frase successiva
        conf = None
        if n + 1 < len(F):
            c2 = [x for x in candidati(F[n + 1], W[idx[buoni[0][1]]]["s"]) if x[0] >= soglia]
            conf = c2[0][1] if c2 else None
        validi = [x for x in buoni if conf is None or x[2] < conf] or buoni[:1]
        best = max(validi, key=lambda x: x[0])
        ult = [x for x in validi if x[0] >= best[0] - 0.08][-1]
        a, b = W[idx[ult[1]]], W[idx[ult[2]]]
        scelte.append({"n": n, "testo": f["testo"], "trovata": True, "score": round(ult[0], 2),
                       "in": a["s"], "out": b["e"], "riprese": len(validi)})
        t = b["e"] - 0.05
    json.dump(scelte, open(prj / "script_match.json", "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    tro = [s for s in scelte if s["trovata"]]
    md = [f"# Allineamento allo script — {prj.name}", f"Frasi: {len(scelte)} · trovate: {len(tro)} · mancanti: {len(scelte)-len(tro)}", "",
          "## Mancanti o diverse"] + [f"- [{s['n']}] {s['testo']} (migliore {s['migliore']})" for s in scelte if not s["trovata"]] + \
         ["", "## Riprese multiple (tenuta l'ultima)"] + [f"- [{s['n']}] {s['riprese']}x @ {s['in']:.1f}s: {s['testo'][:70]}" for s in tro if s["riprese"] > 1]
    (prj / "script_match.md").write_text("\n".join(md), encoding="utf-8")
    print("\n".join(md[:3]))

if __name__ == "__main__":
    main()
