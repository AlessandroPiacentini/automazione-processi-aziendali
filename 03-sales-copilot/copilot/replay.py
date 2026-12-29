"""Replay offline: estrae mic (traccia 1) e audio PC (traccia 2) da una registrazione Meet e li immette nella pipeline."""
from __future__ import annotations

import hashlib
import pathlib
import subprocess
import threading
import time

import numpy as np
import soundfile as sf

from .segmenter import FRAME, SR

ROOT = pathlib.Path(__file__).resolve().parents[1]
CACHE = ROOT / ".cache"


def parse_tempo(s: str | None) -> float | None:
    """'21:30' -> 1290.0 ; '1:02:03' ; '90' -> 90.0"""
    if s is None:
        return None
    p = [float(x) for x in str(s).split(":")]
    t = 0.0
    for x in p:
        t = t * 60 + x
    return t


def estrai(path: str, start: float | None = None, end: float | None = None, log=print):
    """Ritorna (mic, loop) float32 16 kHz mono. Cache su disco per accelerare i test ripetuti."""
    CACHE.mkdir(exist_ok=True)
    key = hashlib.md5(f"{path}|{start}|{end}".encode()).hexdigest()[:12]
    out = {}
    for nome, idx in (("mic", 1), ("loop", 2)):
        wav = CACHE / f"{key}_{nome}.wav"
        if not wav.exists():
            cmd = ["ffmpeg", "-v", "error", "-y"]
            if start:
                cmd += ["-ss", str(start)]
            cmd += ["-i", path]
            if end is not None:
                cmd += ["-t", str(end - (start or 0))]
            cmd += ["-map", f"0:a:{idx}", "-ac", "1", "-ar", str(SR), "-c:a", "pcm_s16le", str(wav)]
            log(f"[replay] estraggo traccia {idx} ({nome})...")
            subprocess.run(cmd, check=True)
        a, _ = sf.read(str(wav), dtype="float32")
        out[nome] = a
    n = min(len(out["mic"]), len(out["loop"]))
    return out["mic"][:n], out["loop"][:n]


def alimenta(pipe, mic: np.ndarray, loop: np.ndarray, speed: float = 1.0, stop: threading.Event | None = None,
             progress=None):
    """Immette i frame nella pipeline. speed=0 -> piu' veloce possibile (STT sincrono)."""
    n = len(mic) // FRAME
    t0 = time.time()
    for i in range(n):
        if stop is not None and stop.is_set():
            break
        pipe.process_frame(mic[i * FRAME:(i + 1) * FRAME], loop[i * FRAME:(i + 1) * FRAME])
        if speed > 0:
            attesa = (i + 1) * FRAME / SR / speed - (time.time() - t0)
            if attesa > 0.02:
                time.sleep(attesa)
        if progress and i % 3125 == 0:
            progress(i * FRAME / SR)
