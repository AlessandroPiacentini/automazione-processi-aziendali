"""SessionRecorder: wav + transcript.jsonl in diretta, poi transcript.md e stats.json a fine sessione."""
from __future__ import annotations

import datetime as dt
import json
import pathlib
import re
import threading

import numpy as np
import soundfile as sf

from .stt import Utterance

ROOT = pathlib.Path(__file__).resolve().parents[1]


def slug(nome: str) -> str:
    s = re.sub(r"[^\w\-]+", "-", nome.strip(), flags=re.U).strip("-")
    return s or "lead"


def mmss(t: float) -> str:
    m, s = divmod(int(t), 60)
    return f"{m:02d}:{s:02d}"


class SessionRecorder:
    def __init__(self, lead: str, base: pathlib.Path | None = None, wav: bool = True):
        base = pathlib.Path(base) if base else ROOT / "sessions"
        stamp = dt.datetime.now().strftime("%Y-%m-%d_%H-%M")
        self.dir = base / f"{stamp}_{slug(lead)}"
        n = 2
        while self.dir.exists():
            self.dir = base / f"{stamp}_{slug(lead)}_{n}"
            n += 1
        self.dir.mkdir(parents=True)
        self.lead = lead
        self.lock = threading.Lock()
        self.jsonl = open(self.dir / "transcript.jsonl", "a", encoding="utf-8", buffering=1)
        self.wav = {}
        if wav:
            for k, nome in (("mic", "mic.wav"), ("loop", "loopback.wav")):
                self.wav[k] = sf.SoundFile(str(self.dir / nome), "w", samplerate=16000, channels=1, subtype="PCM_16")
        self.utterances: list[Utterance] = []

    def write_audio(self, mic: np.ndarray, loop: np.ndarray):
        if self.wav:
            self.wav["mic"].write(mic)
            self.wav["loop"].write(loop)

    def add(self, u: Utterance):
        with self.lock:
            if self.jsonl.closed:
                return
            self.utterances.append(u)
            self.jsonl.write(json.dumps(dict(tipo="frase", **u.to_json()), ensure_ascii=False) + "\n")

    def mark(self, t: float):
        with self.lock:
            self.jsonl.write(json.dumps(dict(tipo="momento", t=round(t, 2)), ensure_ascii=False) + "\n")

    def event(self, kind: str, t: float, **kw):
        with self.lock:
            self.jsonl.write(json.dumps(dict(tipo=kind, t=round(t, 2), **kw), ensure_ascii=False) + "\n")

    def finalize(self, stats: dict) -> pathlib.Path:
        for f in self.wav.values():
            f.close()
        self.jsonl.close()
        with self.lock:
            us = sorted(self.utterances, key=lambda u: u.t_start)
        (self.dir / "transcript.md").write_text(render_md(us), encoding="utf-8")
        stats = dict(stats, lead=self.lead, cartella=str(self.dir))
        (self.dir / "stats.json").write_text(json.dumps(stats, ensure_ascii=False, indent=1), encoding="utf-8")
        return self.dir


NOME = {"ALESSANDRO": "Alessandro", "LEAD": "Lead"}


def _testo_marcato(u: Utterance) -> str:
    if not u.words:
        return u.text
    return " ".join(w + ("[?]" if p < 0.45 else "") for w, p in u.words)


def render_md(us: list[Utterance]) -> str:
    """Turni per speaker; interiezioni (<= 3 parole) dell'altro speaker inline come _(Lead: si)_."""
    turni: list[dict] = []
    for u in us:
        t = _testo_marcato(u)
        n = len(u.text.split())
        if (turni and turni[-1]["k"] != u.speaker and n <= 3 and len(turni[-1]["t"].split()) > 3
                and u.t_start - turni[-1]["e"] < 6):
            turni[-1]["t"] += f" _({NOME[u.speaker]}: {t})_"
            continue
        if turni and turni[-1]["k"] == u.speaker and u.t_start - turni[-1]["e"] < 4:
            turni[-1]["t"] += " " + t
            turni[-1]["e"] = u.t_end
            continue
        turni.append(dict(k=u.speaker, s=u.t_start, e=u.t_end, t=t))
    righe = ["Speaker dal canale audio (certo). [?] = parola a bassa affidabilita'. _(X: ...)_ = interiezione.\n"]
    for t in turni:
        righe.append(f"[{mmss(t['s'])}] **{NOME[t['k']]}:** {t['t']}\n")
    return "\n".join(righe)
