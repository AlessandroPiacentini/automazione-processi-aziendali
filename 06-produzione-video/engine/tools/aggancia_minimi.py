"""Sposta ogni bordo di taglio (out/in tra segmenti NON contigui) sul minimo di energia vicino,
così il taglio cade tra due parole e non mangia sillabe. Uso:
python engine/tools/aggancia_minimi.py <cartella_progetto> [montaggio.json|verticale2.json]
Finestre: out in [-0.15, +0.30] s, in in [-0.30, +0.12] s. Backup *.prima_minimi.json"""
import json, sys, wave, shutil
from pathlib import Path
import numpy as np
prj = Path(sys.argv[1]); nome = sys.argv[2] if len(sys.argv) > 2 else "montaggio.json"
w = wave.open(str(prj / "audio16k.wav")); sr = w.getframerate()
x = np.frombuffer(w.readframes(w.getnframes()), dtype=np.int16).astype(np.float32) / 32768
if w.getnchannels() > 1: x = x.reshape(-1, w.getnchannels()).mean(1)
h = sr // 100; n = len(x) // h
db = 20 * np.log10(np.sqrt((x[:n * h].reshape(n, h) ** 2).mean(1)) + 1e-9)
sm = np.convolve(db, np.ones(3) / 3, "same")
voce = np.percentile(db[db > -60], 90)
f = prj / nome; p = json.loads(f.read_text(encoding="utf-8"))
bk = prj / (f.stem + ".prima_minimi.json")
if not bk.exists(): shutil.copy(f, bk)
seg = p["segmenti"]
tf = prj / "tagli.json"
fissi = []
if tf.exists():
    for a_, b_ in json.loads(tf.read_text(encoding="utf-8")).get("tagli_fissi", []):
        fissi += [a_, b_]
def e_fisso(t): return any(abs(t - q) < 0.05 for q in fissi)
def minimo(t, a, b):
    i0, i1 = int((t + a) * 100), int((t + b) * 100)
    k = i0 + int(np.argmin(sm[i0:i1]))
    return k / 100, sm[k]
cambi = 0
for i, s in enumerate(seg):
    nx = seg[i + 1] if i + 1 < len(seg) else None
    pv = seg[i - 1] if i > 0 else None
    if nx is None or abs(s["out"] - nx["in"]) > 0.01:          # fine reale
        lv = sm[int(s["out"] * 100) - 2:int(s["out"] * 100) + 1].max()
        if lv > voce - 30:
            if e_fisso(s["out"]):   # taglio di contenuto: la parola dopo va tolta, finestra stretta e simmetrica
                t, v = minimo(s["out"], -0.12, 0.12); s["out"] = round(t, 3)
            else:
                t, v = minimo(s["out"], -0.15, 0.30); s["out"] = round(t + 0.03, 3)
            cambi += 1
    if pv is None or abs(pv["out"] - s["in"]) > 0.01:          # inizio reale
        lv = sm[int(s["in"] * 100) - 1:int(s["in"] * 100) + 2].max()
        if lv > voce - 30:
            if e_fisso(s["in"]):   # mai prima del punto scelto: entrerebbe la coda della parola tolta
                t, v = minimo(s["in"], -0.03, 0.15); s["in"] = round(t, 3)
            else:
                t, v = minimo(s["in"], -0.30, 0.12); s["in"] = round(t - 0.02, 3)
            cambi += 1
for a, b in zip(seg, seg[1:]):
    if a["out"] > b["in"]: a["out"] = b["in"]
f.write_text(json.dumps(p, ensure_ascii=False, indent=1), encoding="utf-8")
print(f"voce {voce:.1f} dB, bordi spostati: {cambi}")
