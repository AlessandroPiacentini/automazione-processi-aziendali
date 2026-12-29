"""Concatena video con stesse impostazioni (ffmpeg concat -c copy).
Uso: tools/concatena.py USCITA.mp4 parte1.mp4 parte2.mp4 ..."""
import subprocess, sys, shutil, tempfile, os
from pathlib import Path
out, parti = Path(sys.argv[1]).resolve(), [Path(p).resolve() for p in sys.argv[2:]]
ff = shutil.which("ffmpeg")
with tempfile.NamedTemporaryFile("w", suffix=".txt", delete=False, encoding="utf-8") as f:
    for p in parti: f.write(f"file '{p.as_posix()}'\n")
    lista = f.name
r = subprocess.run([ff, "-y", "-v", "error", "-f", "concat", "-safe", "0", "-i", lista, "-c", "copy", "-movflags", "+faststart", str(out)])
os.unlink(lista)
print("OK" if r.returncode == 0 else "ERRORE", out, flush=True); sys.exit(r.returncode)
