"""Misura del ritardo (latenza dei filtri) tra l'audio grezzo concatenato e quello trattato da render_audio.

I filtri di pulizia/compressione/loudness ritardano il segnale di 30–35 ms: l'audio arriva dopo il video.
`misura()` dà il ritardo in secondi con precisione sotto il millisecondo (correlazione sulla forma d'onda a 16 kHz)."""
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).parent))
import comune as C


def misura(crudo_wav, trattato_wav, max_s: float = 90.0, max_ritardo_s: float = 0.12) -> float:
    """Ritardo (s, positivo = il trattato è in ritardo) del trattato rispetto al crudo, sulla parte iniziale."""
    from scipy.signal import correlate
    x, sr = C.leggi_wav(crudo_wav)
    y, _ = C.leggi_wav(trattato_wav)
    n = int(min(len(x), len(y) - int(max_ritardo_s * sr), max_s * sr))
    if n < sr:
        return 0.0
    L = int(max_ritardo_s * sr)
    e = x[:n].astype(np.float64)
    w = y[:n + 2 * L].astype(np.float64)
    c = correlate(w, e, mode="valid", method="fft")  # lunghezza 2L+1: indice L = ritardo zero
    en = np.sqrt(np.convolve(w ** 2, np.ones(n), mode="valid") + 1e-9) * np.sqrt(np.sum(e ** 2) + 1e-9)
    nc = c / en
    k = int(np.argmax(nc))
    # affidabile se il picco è netto rispetto al resto (con denoise e compressore la correlazione assoluta scende a ~0,25)
    if nc[k] >= 0.1 and nc[k] >= 2.5 * float(np.median(np.abs(nc))):
        return k / sr
    print(f"latenza: misura non affidabile (picco {nc[k]:.2f} a {k / sr * 1000:.0f} ms), nessuna compensazione", flush=True)
    return 0.0
