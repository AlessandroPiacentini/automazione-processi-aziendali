"""Esegue in sequenza più script dell'engine con lo stesso Python; si ferma al primo errore.
Uso (job): {"type":"python","script":"tools/catena.py","args":["v3/bordi.py|PRJ|PRJ/intervalli.json|--piano|verticale2.json", "verticale2.py|PRJ/verticale2.json", ...]}
Ogni argomento è un comando: script e argomenti separati da '|'."""
import subprocess, sys
from pathlib import Path
ENGINE = Path(__file__).resolve().parents[1]
ROOT = ENGINE.parent
for passo in sys.argv[1:]:
    parti = passo.split("|")
    cmd = [sys.executable, "-u", str(ENGINE / parti[0])] + parti[1:]
    print("$", " ".join(cmd), flush=True)
    r = subprocess.run(cmd, cwd=ROOT)
    if r.returncode != 0:
        print(f"CATENA FERMA: {parti[0]} uscito con codice {r.returncode}", flush=True)
        sys.exit(r.returncode)
print("CATENA OK", flush=True)
