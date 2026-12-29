"""Funzioni comuni del motore v3: configurazione, audio, profilo d'energia."""
import json
import shutil
import subprocess
from pathlib import Path

import numpy as np
import soundfile as sf

ROOT = Path(__file__).resolve().parents[2]
CONFIG_PATH = Path(__file__).with_name("config.json")


def _unisci(a: dict, b: dict) -> dict:
    out = dict(a)
    for k, v in b.items():
        out[k] = _unisci(out[k], v) if isinstance(v, dict) and isinstance(out.get(k), dict) else v
    return out


def carica_config(profilo: str = "verticali") -> dict:
    """Configurazione 'comune' + sezione del profilo ('verticali' | 'lezioni')."""
    cfg = json.loads(CONFIG_PATH.read_text(encoding="utf-8"))
    return _unisci(cfg["comune"], cfg[profilo]) | {"profilo": profilo}


def percorso_progetto(p) -> Path:
    p = Path(p)
    return p if p.is_absolute() else ROOT / p


def ffmpeg_bin() -> str:
    return shutil.which("ffmpeg") or "ffmpeg"


def estrai_audio(src, out_wav, t0=None, t1=None, sr=16000) -> Path:
    """Audio mono a `sr` Hz dalla sorgente (MOV/mp4/wav), opzionalmente solo [t0, t1]."""
    cmd = [ffmpeg_bin(), "-y", "-v", "error"]
    if t0 is not None:
        cmd += ["-ss", f"{t0:.3f}"]
    cmd += ["-i", str(src)]
    if t1 is not None:
        cmd += ["-t", f"{t1 - (t0 or 0):.3f}"]
    cmd += ["-vn", "-map", "0:a:0", "-ac", "1", "-ar", str(sr), "-c:a", "pcm_s16le", str(out_wav)]
    subprocess.run(cmd, check=True, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
    return Path(out_wav)


def leggi_wav(path):
    x, sr = sf.read(str(path), dtype="float32", always_2d=False)
    if x.ndim > 1:
        x = x.mean(axis=1)
    return x, sr


def profilo_db(x: np.ndarray, sr: int, passo: float = 0.01, finestra: float = 0.025) -> np.ndarray:
    """RMS in dBFS, un valore ogni `passo` secondi (finestra centrata)."""
    hop, w = int(round(sr * passo)), int(round(sr * finestra))
    n = len(x) // hop + 1
    pad = np.pad(x.astype(np.float64) ** 2, (w // 2, w))
    cs = np.concatenate([[0.0], np.cumsum(pad)])
    i0 = np.arange(n) * hop
    e = (cs[np.minimum(i0 + w, len(cs) - 1)] - cs[np.minimum(i0, len(cs) - 1)]) / w
    return np.maximum(10 * np.log10(e + 1e-10), -100.0).astype(np.float32)


def voiced_frames(x: np.ndarray, sr: int, passo: float = 0.01, soglia: float = 0.45) -> np.ndarray:
    """1 dove c'è intonazione (pitch 70–400 Hz): autocorrelazione normalizzata su finestre di 40 ms."""
    hop, w = int(round(sr * passo)), int(round(sr * 0.04))
    n = len(x) // hop + 1
    xp = np.pad(x.astype(np.float32), (0, w + hop))
    lmin, lmax = int(sr / 400), int(sr / 70)
    out = np.zeros(n, dtype=np.uint8)
    nfft = 1 << (2 * w - 1).bit_length()
    for a in range(0, n, 4000):
        b = min(n, a + 4000)
        idx = (np.arange(a, b) * hop)[:, None] + np.arange(w)[None, :]
        fr = xp[idx] * np.hanning(w).astype(np.float32)
        f = np.fft.rfft(fr, nfft, axis=1)
        ac = np.fft.irfft(f * np.conj(f), nfft, axis=1)[:, :lmax + 1]
        r0 = ac[:, 0] + 1e-9
        pk = ac[:, lmin:lmax + 1].max(axis=1) / r0
        out[a:b] = (pk > soglia) & (r0 > 1e-7)
    return out


def rumore_db(db: np.ndarray, percentile: float = 10, passo: float = 0.01) -> float:
    """Rumore di fondo: percentile basso del livello mediato su 50 ms."""
    k = max(1, int(0.05 / passo))
    lin = 10 ** (db / 10)
    sm = np.convolve(lin, np.ones(k) / k, mode="same")
    return float(np.percentile(10 * np.log10(sm + 1e-10), percentile))


def salva_json(obj, path):
    Path(path).write_text(json.dumps(obj, ensure_ascii=False, indent=1), encoding="utf-8")


def carica_json(path):
    return json.loads(Path(path).read_text(encoding="utf-8"))


def rivaluta_tratti(tratti: list, parole: list, floor: float) -> list:
    """Una `voce_non_trascritta` breve (< 0,2 s) e debole, attaccata a una parola (entro 0,25 s dopo la fine o 0,15 s
    prima dell'inizio), è la coda/testa di quella parola e non una parola saltata: diventa `rumore`. Idempotente."""
    for t in tratti:
        if t["tipo"] != "voce_non_trascritta" or t["e"] - t["s"] >= 0.2 or t["db_max"] > floor + 25:
            continue
        dopo = any(0 <= t["s"] - w["e"] <= 0.25 for w in parole)
        prima = any(0 <= w["s"] - t["e"] <= 0.15 for w in parole)
        if dopo or prima:
            t["tipo"] = "rumore"
            t["nota"] = "coda_o_testa_di_parola"
    return tratti
