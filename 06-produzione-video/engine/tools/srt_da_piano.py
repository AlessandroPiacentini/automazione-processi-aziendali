"""SRT dal piano: parole tenute (centro dentro un segmento) rimappate sul tempo montato.
Uso: srt_da_piano.py PRJ montaggio.json uscita.srt [correzioni.json]"""
import json, sys
prj, piano, out = sys.argv[1:4]
fix = json.load(open(sys.argv[4], encoding="utf-8")) if len(sys.argv) > 4 else {}
W = json.load(open(f"{prj}/ascolto.json", encoding="utf-8"))["parole"]
m = json.load(open(f"{prj}/{piano}", encoding="utf-8"))
t0 = float((m.get("intro") or {}).get("props", {}).get("durata_s", 0)) if m.get("intro") else 0.0
kept, acc = [], t0
for s in m["segmenti"]:
    for w in W:
        c = (w["s"] + w["e"]) / 2
        if s["in"] <= c <= s["out"]:
            kept.append((w["i"], acc + w["s"] - s["in"], acc + w["e"] - s["in"], w["w"].strip()))
    acc += s["out"] - s["in"]
for k, v in fix.items():  # "i" -> testo nuovo ("" = togli)
    kept = [(i, a, b, (v if str(i) == k else t)) for i, a, b, t in kept]
kept = [x for x in kept if x[3]]
blocks, cur = [], []
for x in kept:
    if cur and not x[3].startswith(chr(39)) and (x[1] - cur[-1][2] > 0.7 or len(" ".join(y[3] for y in cur + [x])) > 42 or cur[-1][3][-1:] in ".?!"):
        blocks.append(cur); cur = []
    cur.append(x)
if cur: blocks.append(cur)
f = lambda t: "%02d:%02d:%02d,%03d" % (t // 3600, t % 3600 // 60, int(t % 60), int(round((t % 1) * 1000)) % 1000)
txt = []
for n, b in enumerate(blocks, 1):
    end = b[-1][2] + 0.15
    if n < len(blocks): end = min(end, blocks[n][0][1] - 0.02)
    txt.append(f"{n}\n{f(b[0][1])} --> {f(end)}\n{' '.join(y[3] for y in b).replace(' ,', ',').replace(chr(39)+' ', chr(39)).replace(' '+chr(39), chr(39))}\n")
open(out, "w", encoding="utf-8").write("\n".join(txt)); print("srt", len(blocks))
