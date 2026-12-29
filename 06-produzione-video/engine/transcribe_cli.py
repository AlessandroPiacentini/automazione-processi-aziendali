"""Trascrizione con faster-whisper su GPU, timestamp per parola.

Uso: python transcribe_cli.py INPUT [--model large-v3] [--language it] [--output out.json]
Se large-v3 non entra in memoria (o fallisce) riprova con medium.
"""
import argparse
import json
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from cuda_setup import setup_cuda_dlls

setup_cuda_dlls()
from faster_whisper import WhisperModel


def run(input_path, model, language):
    t0 = time.time()
    m = WhisperModel(model, device="cuda", compute_type="int8_float16")
    t_load = time.time() - t0
    t1 = time.time()
    segments, info = m.transcribe(str(input_path), language=language, word_timestamps=True, vad_filter=True)
    out = []
    for s in segments:
        out.append({
            "start": float(s.start), "end": float(s.end), "text": s.text.strip(),
            "words": [
                {"word": w.word, "start": float(w.start), "end": float(w.end), "prob": float(w.probability)}
                for w in s.words or []
            ],
        })
    return {
        "model": model, "compute_type": "int8_float16", "device": "cuda",
        "language": info.language, "duration": float(info.duration),
        "load_seconds": round(t_load, 2), "transcribe_seconds": round(time.time() - t1, 2),
        "segments": out,
        "text": " ".join(s["text"] for s in out),
    }


def transcribe(input_path, model="large-v3", language="it"):
    try:
        return run(input_path, model, language)
    except Exception as e:
        if model != "large-v3":
            raise
        print(f"large-v3 fallito ({type(e).__name__}: {e}); riprovo con medium", file=sys.stderr, flush=True)
        r = run(input_path, "medium", language)
        r["fallback_from"] = "large-v3"
        return r


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("input")
    ap.add_argument("--model", default="large-v3")
    ap.add_argument("--language", default="it")
    ap.add_argument("--output")
    a = ap.parse_args()
    r = transcribe(a.input, a.model, None if a.language == "auto" else a.language)
    if a.output:
        Path(a.output).write_text(json.dumps(r, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps({k: v for k, v in r.items() if k != "segments"}, ensure_ascii=False))
