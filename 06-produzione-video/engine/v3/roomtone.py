"""Room tone: tappeto del rumore di fondo REALE, preso dal tratto più silenzioso della ripresa.

Messo sotto i tagli evita i "buchi digitali" (silenzio assoluto) nelle dissolvenze di 10 ms.
Il tratto è reso ciclabile (giunzione sfumata) e salvato in float32 per non perdere i livelli molto bassi.
"""
import sys
import tempfile
from pathlib import Path

import numpy as np
import soundfile as sf

sys.path.insert(0, str(Path(__file__).parent))
import comune as C


def crea(src, prj, finestra_s: float = 1.5):
    """Scrive PROGETTO/roomtone.wav (mono 48 kHz float32) e ritorna il percorso; None se non c'è un fondo utilizzabile."""
    prj = Path(prj)
    with tempfile.TemporaryDirectory() as td:
        w16 = C.estrai_audio(src, Path(td) / "a16.wav", sr=16000)
        x, sr = C.leggi_wav(w16)
    db = C.profilo_db(x, sr, 0.01, 0.025)
    n = int(finestra_s / 0.01)
    if len(db) < n + 10:
        return None
    lin = 10 ** (db.astype(np.float64) / 10)
    cs = np.concatenate([[0.0], np.cumsum(lin)])
    media = (cs[n:] - cs[:-n]) / n
    # tratto più silenzioso, ma niente silenzio digitale puro (< -95 dB): non c'è un fondo da copiare
    k = int(np.argmin(media))
    livello = 10 * np.log10(media[k] + 1e-12)
    if livello < -95:
        return None
    t0 = k * 0.01
    out = prj / "roomtone.wav"
    with tempfile.TemporaryDirectory() as td:
        grezzo = C.estrai_audio(src, Path(td) / "rt.wav", t0, t0 + finestra_s, sr=48000)
        y, sr2 = C.leggi_wav(grezzo)
    m = int(0.08 * sr2)  # giunzione ciclica: la coda sfuma nella testa
    r = np.linspace(0, 1, m, dtype=np.float32)
    y2 = y.copy()
    y2[:m] = y[:m] * r + y[-m:] * (1 - r)
    sf.write(str(out), y2[:-m], sr2, subtype="FLOAT")
    C.salva_json({"t_sorgente": round(t0, 2), "livello_db": round(float(livello), 1)}, prj / "roomtone.json")
    return out
