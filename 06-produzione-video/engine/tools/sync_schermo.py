"""Calcola offset tra audio schermo (OBS) e camera (iPhone): t_iphone = t_schermo + off.
Uso: sync_schermo.py camera.mov schermo.mp4 out.json"""
import subprocess, sys, json, numpy as np
from scipy.signal import correlate
SR = 8000
def wav(f, dur=None):
    cmd = ["ffmpeg", "-v", "error", "-i", f, "-ac", "1", "-ar", str(SR)] + (["-t", str(dur)] if dur else []) + ["-f", "s16le", "-"]
    return np.frombuffer(subprocess.run(cmd, capture_output=True, check=True).stdout, np.int16).astype(np.float32)
cam, scr = wav(sys.argv[1]), wav(sys.argv[2])
def env(x): 
    x = np.abs(x); k = SR // 100; n = len(x) // k; return x[:n*k].reshape(n, k).mean(1)
ec, es = env(cam), env(scr)
res = []
for start in (10, 60, 150):
    seg = es[start*100:(start+40)*100]
    if len(seg) < 1000: continue
    seg = (seg - seg.mean()) / (seg.std() + 1e-9); c = correlate((ec - ec.mean()) / (ec.std() + 1e-9), seg, mode="valid")
    i = int(np.argmax(c)); res.append(round(i / 100 - start, 3)); 
# raffinamento sul segnale pieno attorno al valore mediano
off = float(np.median(res)); s0 = 60
a = scr[s0*SR:(s0+20)*SR]; lo = int((s0 + off - 0.2) * SR); b = cam[lo: lo + len(a) + int(0.4*SR)]
c = correlate(b, a, mode="valid"); fine = (lo + int(np.argmax(c))) / SR - s0
json.dump({"offset_s": round(fine, 3), "stime_grezze": res}, open(sys.argv[3], "w")); print("offset", fine, res)
