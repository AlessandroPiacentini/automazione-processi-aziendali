"""Taglia un video finito tenendo solo gli intervalli indicati (file JSON: {"tieni": [[da, a], ...]}),
con dissolvenza audio di 20 ms a ogni giunzione, e rifà l'SRT spostando i sottotitoli.
Uso: tools/taglia_finale.py INGRESSO.mp4 USCITA.mp4 tagli.json [INGRESSO.srt]"""
import json, re, subprocess, sys, shutil
from pathlib import Path
ROOT = Path(__file__).resolve().parents[2]
src, out, piano = (ROOT / a for a in sys.argv[1:4])
srt = ROOT / sys.argv[4] if len(sys.argv) > 4 else None
tieni = json.loads(piano.read_text(encoding="utf-8"))["tieni"]
f = 0.02
# ogni intervallo codificato a parte (il sorgente cambia parametri colore a metà: un concat nel filtro si blocca),
# poi unione con il demuxer concat senza ricodifica
ff = shutil.which("ffmpeg")
tmp = out.parent / (out.stem + "_pezzi"); tmp.mkdir(exist_ok=True)
lista = []
for i, (a, b) in enumerate(tieni):
    p = tmp / f"pezzo_{i:02}.mp4"
    cmd = [ff, "-hide_banner", "-nostdin", "-y", "-ss", f"{a:.3f}", "-to", f"{b:.3f}", "-i", str(src),
           "-vf", "setpts=N/30/TB,scale=1920:1080,format=yuv420p,setsar=1", "-af", f"afade=t=in:d={f},afade=t=out:st={b - a - f:.3f}:d={f},aresample=48000",
           "-fps_mode", "passthrough", "-shortest", "-c:v", "h264_nvenc", "-preset", "p6", "-rc", "vbr", "-cq", "18", "-b:v", "14M", "-maxrate", "24M",
           "-bf", "0", "-g", "60", "-c:a", "aac", "-b:a", "192k", "-ar", "48000", "-ac", "2", str(p)]
    r = subprocess.run(cmd)
    if r.returncode: sys.exit(r.returncode)
    lista.append(f"file '{p.as_posix()}'")
lf = tmp / "lista.txt"; lf.write_text("\n".join(lista), encoding="utf-8")
r = subprocess.run([ff, "-hide_banner", "-nostdin", "-y", "-f", "concat", "-safe", "0", "-i", str(lf), "-c", "copy", "-movflags", "+faststart", str(out)])
if r.returncode: sys.exit(r.returncode)
if srt and srt.exists():
    def t(x): h, m, s = x.split(":"); return int(h) * 3600 + int(m) * 60 + float(s.replace(",", "."))
    def fmt(x): h = int(x // 3600); m = int(x % 3600 // 60); return f"{h:02}:{m:02}:{x % 60:06.3f}".replace(".", ",")
    def mappa(x):
        acc = 0.0
        for a, b in tieni:
            if a <= x <= b: return acc + x - a
            acc += b - a
        return None
    righe = []
    for blk in srt.read_text(encoding="utf-8").strip().split("\n\n"):
        l = blk.split("\n")
        if len(l) < 3: continue
        a, b = (t(x) for x in l[1].split(" --> "))
        ma, mb = mappa(a), mappa(b)
        if ma is None or mb is None or mb <= ma: continue
        righe.append(f"{len(righe) + 1}\n{fmt(ma)} --> {fmt(mb)}\n" + "\n".join(l[2:]) + "\n")
    out.with_suffix(".srt").write_text("\n".join(righe), encoding="utf-8")
    print("srt", len(righe), "righe")
print("OK", out)
