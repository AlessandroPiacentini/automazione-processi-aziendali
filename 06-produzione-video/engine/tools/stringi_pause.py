"""Stringe le pause dentro i segmenti di un piano verticale2.json usando l'energia audio (audio16k.wav del progetto).
Uso: python engine/tools/stringi_pause.py <cartella_progetto> [max_pausa=0.22] [margine=0.07]
Divide i segmenti dove c'e' silenzio > max_pausa e rifila i bordi. Salva backup verticale2.prima_pause.json."""
import json, sys, wave, shutil
from pathlib import Path
import numpy as np

prj = Path(sys.argv[1]); NOME = sys.argv[4] if len(sys.argv) > 4 else "verticale2.json"; maxp = float(sys.argv[2]) if len(sys.argv) > 2 else 0.22
marg = float(sys.argv[3]) if len(sys.argv) > 3 else 0.07
w = wave.open(str(prj / "audio16k.wav")); sr = w.getframerate()
x = np.frombuffer(w.readframes(w.getnframes()), dtype=np.int16).astype(np.float32) / 32768
if w.getnchannels() > 1: x = x.reshape(-1, w.getnchannels()).mean(1)
hop = int(sr * 0.01); n = len(x) // hop
rms = np.sqrt((x[:n * hop].reshape(n, hop) ** 2).mean(1) + 1e-10); db = 20 * np.log10(rms)
p = json.loads((prj / NOME).read_text(encoding="utf-8"))
parole = json.loads((prj / "parole.json").read_text(encoding="utf-8"))
voce = np.percentile(db[db > -60], 90); soglia = voce - 28; coda = voce - 40
marg_fine = 0.10
print(f"voce p90 {voce:.1f} dB, soglia {soglia:.1f} dB")
att = db > soglia
nuovi = []
for s in sorted(p["segmenti"], key=lambda s: s["in"]):
    a, b = int(s["in"] * 100), int(s["out"] * 100)
    on = att[a:b]
    if not on.any(): continue
    # isole di voce dentro il segmento, unite se il buco <= maxp
    idx = np.flatnonzero(on); isole = [[idx[0], idx[0]]]
    for i in idx[1:]:
        if (i - isole[-1][1]) / 100 <= maxp: isole[-1][1] = i
        else: isole.append([i, i])
    for i0, i1 in isole:
        if (i1 - i0) < 6: continue  # click < 60 ms
        g0, g1 = a + i0, a + i1 + 1
        # la coda delle parole (ultima sillaba) scende piano: estendi la fine finché c'è voce
        # sopra la soglia "coda" (voce - 40 dB); ti fermi a 80 ms di silenzio vero, max 0,40 s
        k = g1; zitto = 0
        while k < len(db) and k - g1 < 40:
            zitto = zitto + 1 if db[k] < coda else 0
            if zitto >= 8: break
            k += 1
        g1 = k - zitto
        # stesso all'inizio (attacco della prima consonante), max 0,15 s
        k = g0; zitto = 0
        while k > 0 and g0 - k < 15:
            zitto = zitto + 1 if db[k - 1] < coda else 0
            if zitto >= 6: break
            k -= 1
        g0 = k + zitto
        t0 = g0 / 100 - marg; t1 = g1 / 100 + marg_fine
        # l'inizio non va mai prima del segmento scelto (prenderebbe la coda della parola scartata prima)
        t0 = max(t0, s["in"] - 0.05)
        # la fine non entra mai in una parola scartata (es. "Blocco 4" letto dallo script, ripresa)
        dopo = [w for w in parole if w["s"] >= (a + i1) / 100 - 0.02 and not any(x["in"] - 0.05 <= w["s"] < x["out"] for x in p["segmenti"])]
        if dopo and t1 > dopo[0]["s"] + 0.03:
            t1 = max((a + i1 + 1) / 100 + 0.04, dopo[0]["s"] + 0.03)
        nuovi.append({"in": round(t0, 3), "out": round(t1, 3)})
    # mai sovrapposti
    for x, y in zip(nuovi, nuovi[1:]):
        if x["out"] > y["in"]: x["out"] = y["in"]
prima = sum(s["out"] - s["in"] for s in p["segmenti"]); dopo = sum(s["out"] - s["in"] for s in nuovi)
bk = prj / (Path(NOME).stem + ".prima_pause.json")
if not bk.exists(): shutil.copy(prj / NOME, bk)
p["segmenti"] = nuovi
(prj / NOME).write_text(json.dumps(p, ensure_ascii=False, indent=1), encoding="utf-8")
print(f"segmenti {len(nuovi)}, {prima:.1f}s -> {dopo:.1f}s")
