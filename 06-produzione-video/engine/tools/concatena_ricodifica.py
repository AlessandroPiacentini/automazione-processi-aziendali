"""Concatena parti con impostazioni diverse (es. range colore) ricodificando il video.
Uso: tools/concatena_ricodifica.py USCITA.mp4 parte1.mp4 parte2.mp4 ..."""
import subprocess, sys, shutil, tempfile, os
from pathlib import Path
out, parti = Path(sys.argv[1]).resolve(), [Path(p).resolve() for p in sys.argv[2:]]
out.parent.mkdir(parents=True, exist_ok=True)
ff = shutil.which("ffmpeg")
with tempfile.NamedTemporaryFile("w", suffix=".txt", delete=False, encoding="utf-8") as f:
    for p in parti: f.write(f"file '{p.as_posix()}'\n")
    lista = f.name
r = subprocess.run([ff, "-y", "-v", "error", "-stats", "-f", "concat", "-safe", "0", "-i", lista,
                    "-vf", "scale=out_range=tv:out_color_matrix=bt709,format=yuv420p", "-color_range", "tv",
                    "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709",
                    "-c:v", "libx264", "-preset", "medium", "-crf", "17", "-r", "30",
                    "-c:a", "aac", "-b:a", "192k", "-ar", "48000", "-movflags", "+faststart", str(out)])
os.unlink(lista)
print("OK" if r.returncode == 0 else "ERRORE", out, flush=True); sys.exit(r.returncode)
