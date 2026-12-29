"""STT worker: faster-whisper su GPU, coda unica per i due canali."""
from __future__ import annotations

import math
import os
import queue
import re
import threading
import time
from dataclasses import dataclass, field

import numpy as np

from .segmenter import Segment

# Allucinazioni tipiche di Whisper su rumore/silenzio
ALLUC_SEMPRE = re.compile(r"sottotitoli|amara\.org|iscriviti al canale", re.I)
ALLUC_CORTE = re.compile(
    r"grazie (a tutti )?per (la visione|l'attenzione)|alla prossima|musica|applausi|www\.|"
    r"all right|thank you|we will|peace|adi[oó]s|\bbye\b|\byou\b", re.I)


@dataclass
class Utterance:
    speaker: str
    t_start: float
    t_end: float
    text: str
    avg_prob: float
    words: list = field(default_factory=list)   # [(parola, prob)]

    def to_json(self) -> dict:
        return dict(speaker=self.speaker, t_start=round(self.t_start, 2), t_end=round(self.t_end, 2),
                    text=self.text, avg_prob=round(self.avg_prob, 3),
                    words=[(w, round(p, 3)) for w, p in self.words])


def _prepara_cuda_dll():
    """ctranslate2 cerca cublas/cudnn: le porta con se' torch (cu121)."""
    try:
        import torch
        lib = os.path.join(os.path.dirname(torch.__file__), "lib")
        if os.path.isdir(lib):
            os.add_dll_directory(lib)
            os.environ["PATH"] = lib + os.pathsep + os.environ.get("PATH", "")
    except Exception:
        pass


def carica_modello(cfg: dict, log=print):
    _prepara_cuda_dll()
    from faster_whisper import WhisperModel
    s = cfg["stt"]
    tentativi = [(s["model"], s["device"], s["compute_type"]),
                 (s["model"], s["device"], "int8_float32"),
                 (s["fallback_model"], s["device"], s["compute_type"])]
    ultimo = None
    for nome, dev, ct in tentativi:
        try:
            t = time.time()
            m = WhisperModel(nome, device=dev, compute_type=ct)
            log(f"[stt] modello {nome} ({dev}/{ct}) caricato in {time.time() - t:.0f}s")
            return m
        except Exception as e:  # noqa: BLE001
            ultimo = e
            log(f"[stt] {nome}/{ct} non disponibile: {e}")
    raise RuntimeError(f"nessun modello Whisper utilizzabile: {ultimo}")


def trascrivi(model, cfg: dict, audio: np.ndarray, beam_size: int | None = None, t_offset: float = 0.0):
    """Trascrive un array float32 16 kHz. Ritorna (testo, avg_prob, [(parola, prob)])."""
    s = cfg["stt"]
    segs, _info = model.transcribe(
        audio, language=s["language"], beam_size=beam_size or s["beam_size"], vad_filter=False,
        word_timestamps=True, condition_on_previous_text=False,
        initial_prompt=s["glossario"] if s.get("glossario_live") else None,
        no_speech_threshold=0.6)
    testo, parole = [], []
    for sg in segs:
        if sg.no_speech_prob > s["no_speech_max"] and sg.avg_logprob < -0.8:
            continue
        testo.append(sg.text.strip())
        for w in (sg.words or []):
            parole.append((w.word.strip(), float(w.probability)))
    t = " ".join(testo).strip()
    if not t or ALLUC_SEMPRE.search(t) or (len(t.split()) <= 5 and ALLUC_CORTE.search(t)):
        return "", 0.0, []
    avg = sum(p for _, p in parole) / len(parole) if parole else 0.0
    if len(t.split()) <= 2 and avg < 0.55:   # frasi cortissime e incerte = quasi sempre rumore
        return "", 0.0, []
    return t, avg, parole


class SttWorker:
    """Thread che consuma i segmenti dalla coda e chiama `on_utterance(Utterance)`."""

    def __init__(self, cfg: dict, on_utterance, log=print, model=None):
        self.cfg = cfg
        self.on_utterance = on_utterance
        self.log = log
        self.model = model
        self.q: queue.Queue[Segment | None] = queue.Queue()
        self.thread: threading.Thread | None = None
        self.pronto = threading.Event()
        self.errore: str | None = None
        self.ultima_latenza = 0.0
        self.lat_totali: list[float] = []     # dalla chiusura del segmento al testo pronto (coda inclusa)
        self.lat_stt: list[float] = []
        self.coda_max = 0
        self.pending = 0
        self.busy = False

    def start(self):
        self.thread = threading.Thread(target=self._run, daemon=True, name="stt")
        self.thread.start()

    def _run(self):
        try:
            if self.model is None:
                self.model = carica_modello(self.cfg, self.log)
            # riscaldamento: la prima chiamata CUDA e' lenta
            self.model.transcribe(np.zeros(16000, dtype="float32"), language="it", beam_size=1)
        except Exception as e:  # noqa: BLE001
            self.errore = str(e)
            self.log(f"[stt] ERRORE: {e}")
            self.pronto.set()
            return
        self.pronto.set()
        while True:
            seg = self.q.get()
            if seg is None:
                break
            self.pending = self.q.qsize()
            self.busy = True
            try:
                self.elabora(seg)
            finally:
                self.busy = False

    def elabora(self, seg: Segment):
        t = time.time()
        try:
            testo, avg, parole = trascrivi(self.model, self.cfg, seg.audio)
        except Exception as e:  # noqa: BLE001
            self.log(f"[stt] errore su segmento: {e}")
            return
        self.ultima_latenza = time.time() - t
        self.lat_stt.append(self.ultima_latenza)
        self.lat_totali.append(time.time() - seg.wall)
        if testo:
            self.on_utterance(Utterance(seg.speaker, seg.t_start, seg.t_end, testo, avg, parole))

    def submit(self, seg: Segment):
        self.q.put(seg)
        self.coda_max = max(self.coda_max, self.q.qsize())

    def riepilogo_latenza(self) -> dict:
        def pct(v, q):
            return round(sorted(v)[min(len(v) - 1, int(len(v) * q))], 2) if v else None
        return dict(segmenti=len(self.lat_totali), totale_mediana_s=pct(self.lat_totali, 0.5),
                    totale_p95_s=pct(self.lat_totali, 0.95), totale_max_s=pct(self.lat_totali, 1.0),
                    stt_mediana_s=pct(self.lat_stt, 0.5), stt_max_s=pct(self.lat_stt, 1.0), coda_max=self.coda_max)

    def stop(self, drain: bool = True):
        if not drain:
            try:
                while True:
                    self.q.get_nowait()
            except queue.Empty:
                pass
        self.q.put(None)
        if self.thread:
            self.thread.join(timeout=120)
