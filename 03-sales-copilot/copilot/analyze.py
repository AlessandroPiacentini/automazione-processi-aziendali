"""Analisi post-call:  python -m copilot.analyze sessions\\2026-..._lead

1. ritrascrive mic.wav / loopback.wav con large-v3-turbo, beam 5, VAD, glossario (qualita' massima)
2. chiama `claude -p` con prompts/analisi_call.md
3. salva transcript_finale.md e analisi.md
"""
from __future__ import annotations

import argparse
import json
import pathlib
import shutil
import subprocess
import sys

import numpy as np
import soundfile as sf
import yaml

from .session import mmss
from .stt import _prepara_cuda_dll

ROOT = pathlib.Path(__file__).resolve().parents[1]
NOMI = {"mic": "Alessandro", "loop": "Lead"}


def ritrascrivi(cartella: pathlib.Path, cfg: dict, lead: str, log=print) -> str:
    _prepara_cuda_dll()
    from faster_whisper import WhisperModel
    s = cfg["stt"]
    try:
        model = WhisperModel(s["model"], device=s["device"], compute_type=s["compute_type"])
    except Exception as e:  # noqa: BLE001
        log(f"GPU non disponibile ({e}): provo su CPU")
        model = WhisperModel(s["model"], device="cpu", compute_type="int8")
    glossario = s["glossario"].replace("Alessandro Piacentini,", f"{lead},")
    parole = []
    for key, wav in (("mic", "mic.wav"), ("loop", "loopback.wav")):
        a, _ = sf.read(str(cartella / wav), dtype="float32")
        if key == "mic":   # filtro leggero come nelle trascrizioni di riferimento
            a = a - np.mean(a)
        log(f"ritrascrivo {wav} ({len(a) / 16000 / 60:.1f} min)...")
        segs, _ = model.transcribe(a, language="it", beam_size=5, vad_filter=True, word_timestamps=True,
                                   vad_parameters=dict(min_silence_duration_ms=500),
                                   condition_on_previous_text=False, initial_prompt=glossario)
        for sg in segs:
            for w in sg.words or []:
                parole.append(dict(k=key, s=w.start, e=w.end, w=w.word.strip(), p=w.probability))
    parole.sort(key=lambda d: d["s"])
    turni: list[dict] = []
    for d in parole:
        w = d["w"] + ("[?]" if d["p"] < 0.45 else "")
        if turni and turni[-1]["k"] == d["k"] and d["s"] - turni[-1]["e"] < 1.5:
            turni[-1]["t"].append(w)
            turni[-1]["e"] = d["e"]
        else:
            turni.append(dict(k=d["k"], s=d["s"], e=d["e"], t=[w]))
    fusi: list[dict] = []
    for t in turni:
        if fusi and fusi[-1]["k"] == t["k"]:
            fusi[-1]["t"] += t["t"]
            fusi[-1]["e"] = t["e"]
        elif fusi and len(t["t"]) <= 3 and len(fusi[-1]["t"]) > 3:
            fusi[-1]["t"].append(f"_({NOMI[t['k']]}: {' '.join(t['t'])})_")
        else:
            fusi.append(dict(t, t=list(t["t"])))
    righe = ["Speaker dal canale audio (certo). [?] = parola a bassa affidabilita'. _(X: ...)_ = interiezione.\n"]
    for t in fusi:
        righe.append(f"[{mmss(t['s'])}] **{NOMI[t['k']]}:** {' '.join(t['t'])}\n")
    return "\n".join(righe)


def chiama_claude(prompt: str, timeout: int = 600) -> str:
    exe = shutil.which("claude")
    if not exe:
        raise RuntimeError("`claude` non trovato nel PATH")
    p = subprocess.run([exe, "-p", "--output-format", "json"], input=prompt, capture_output=True, text=True,
                       encoding="utf-8", timeout=timeout)
    if p.returncode != 0:
        raise RuntimeError(f"claude -p ha fallito: {p.stderr[:300]}")
    d = json.loads(p.stdout)
    if d.get("is_error"):
        raise RuntimeError(f"claude -p errore: {d.get('result')}")
    return d["result"]


def sessioni_precedenti(cartella: pathlib.Path, quante: int = 3) -> str:
    fratelli = sorted(p for p in cartella.parent.iterdir() if p.is_dir() and p != cartella and p.name < cartella.name
                      and (p / "analisi.md").exists())[-quante:]
    out = []
    for p in fratelli:
        testo = (p / "analisi.md").read_text(encoding="utf-8")
        out.append(f"### Sessione {p.name}\n{testo[:2500]}")
    return "\n\n".join(out) or "(nessuna sessione precedente)"


def main(argv=None):
    ap = argparse.ArgumentParser(prog="copilot.analyze")
    ap.add_argument("cartella")
    ap.add_argument("--no-ritrascrivi", action="store_true", help="usa transcript.md della sessione (piu' veloce)")
    ap.add_argument("--no-claude", action="store_true", help="solo ritrascrizione")
    a = ap.parse_args(argv)
    cartella = pathlib.Path(a.cartella).resolve()
    cfg = yaml.safe_load((ROOT / "config.yaml").read_text(encoding="utf-8"))
    stats = json.loads((cartella / "stats.json").read_text(encoding="utf-8")) if (cartella / "stats.json").exists() else {}
    lead = stats.get("lead", "Lead")

    if a.no_ritrascrivi or not (cartella / "mic.wav").exists():
        trascr = (cartella / "transcript.md").read_text(encoding="utf-8")
    else:
        trascr = ritrascrivi(cartella, cfg, lead)
        (cartella / "transcript_finale.md").write_text(trascr, encoding="utf-8")
        print("scritto transcript_finale.md")
    if a.no_claude:
        return 0

    prompt = (ROOT / "prompts" / "analisi_call.md").read_text(encoding="utf-8")
    lead_md = (ROOT / "lead.md").read_text(encoding="utf-8") if (ROOT / "lead.md").exists() else "(nessuna nota)"
    playbook = (ROOT / "playbook.md").read_text(encoding="utf-8")
    mp = pathlib.Path(cfg.get("manuale", ""))
    manuale = mp.read_text(encoding="utf-8") if mp.is_file() else "(manuale non trovato)"
    completo = (f"{prompt}\n\n# MANUALE DI VENDITA (metodo di riferimento)\n{manuale}\n\n# PLAYBOOK\n{playbook}\n\n# NOTA PRE-CALL SUL LEAD\n{lead_md}\n\n"
                f"# STATISTICHE DELLA SESSIONE (dal copilot)\n{json.dumps(stats, ensure_ascii=False)[:4000]}\n\n"
                f"# SESSIONI PRECEDENTI\n{sessioni_precedenti(cartella)}\n\n# TRASCRIZIONE\n{trascr}")
    print("chiamo claude -p ...")
    risposta = chiama_claude(completo)
    (cartella / "analisi.md").write_text(risposta, encoding="utf-8")
    print("scritto analisi.md")
    return 0


if __name__ == "__main__":
    sys.exit(main())
