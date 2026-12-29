"""VAD per canale + segmentazione + anti-rientro. Lavora a frame di 512 campioni (32 ms) a 16 kHz."""
from __future__ import annotations

import time
from dataclasses import dataclass, field

import numpy as np

SR = 16000
FRAME = 512
FRAME_S = FRAME / SR


@dataclass
class Segment:
    speaker: str
    t_start: float
    t_end: float
    audio: np.ndarray   # float32 mono 16 kHz
    wall: float = field(default_factory=time.time)   # istante (orologio) di chiusura, per misurare la latenza


def rms_db(x: np.ndarray) -> float:
    if x.size == 0:
        return -120.0
    return float(20 * np.log10(np.sqrt(np.mean(x.astype(np.float64) ** 2)) + 1e-9))


class SileroVad:
    """Una istanza per canale: il modello e' a stato."""

    def __init__(self):
        import torch
        from silero_vad import load_silero_vad
        torch.set_num_threads(1)
        self.torch = torch
        self.model = load_silero_vad()

    def prob(self, frame: np.ndarray) -> float:
        with self.torch.no_grad():
            return float(self.model(self.torch.from_numpy(frame), SR).item())

    def reset(self):
        self.model.reset_states()


class ChannelSegmenter:
    """Macchina a stati: apre su parlato, chiude dopo `silence_ms` di silenzio o `max_segment_s` di parlato."""

    def __init__(self, speaker: str, cfg: dict, vad: SileroVad | None = None):
        self.speaker = speaker
        c = cfg["segmenter"]
        self.vad = vad
        self.th = c["vad_threshold"]
        self.th_low = max(0.15, self.th - 0.15)
        self.sil_frames = max(1, int(c["silence_ms"] / 1000 / FRAME_S))
        self.max_frames = int(c["max_segment_s"] / FRAME_S)
        self.min_speech = max(1, int(c["min_speech_ms"] / 1000 / FRAME_S))
        self.preroll = max(0, int(c["preroll_ms"] / 1000 / FRAME_S))
        self.reset()

    def reset(self):
        self.frames: list[np.ndarray] = []
        self.probs: list[float] = []
        self.pre: list[np.ndarray] = []
        self.active = False
        self.sil = 0
        self.speech_frames = 0
        self.t0 = 0.0
        if self.vad:
            self.vad.reset()

    def process(self, frame: np.ndarray, t: float, gate_open: bool = True):
        """Ritorna (speech: bool, segmento|None). `t` = tempo media dell'inizio del frame."""
        p = self.vad.prob(frame) if (self.vad and gate_open) else 0.0
        speech = p >= self.th
        seg = None
        if not self.active:
            self.pre.append(frame)
            if len(self.pre) > self.preroll + 1:
                self.pre.pop(0)
            if speech:
                self.active = True
                self.frames = list(self.pre)
                self.probs = [0.0] * (len(self.frames) - 1) + [p]
                self.t0 = t - (len(self.frames) - 1) * FRAME_S
                self.speech_frames = 1
                self.sil = 0
        else:
            self.frames.append(frame)
            self.probs.append(p)
            if speech:
                self.speech_frames += 1
                self.sil = 0
            elif p < self.th_low:
                self.sil += 1
            if self.sil >= self.sil_frames:
                seg = self._close(t + FRAME_S)
            elif len(self.frames) >= self.max_frames:
                seg = self._taglio_morbido()
        return speech, seg

    def flush(self, t: float):
        return self._close(t) if self.active else None

    def _taglio_morbido(self):
        """Segmento troppo lungo: taglia nel punto piu' "vuoto" degli ultimi 3 s (non a meta' parola) e
        riparte dal resto, cosi' Whisper non riceve frasi spezzate."""
        n = len(self.frames)
        da = max(self.min_speech, n - int(3.0 / FRAME_S))
        k = min(range(da, n), key=lambda i: (self.probs[i], -i))
        if self.probs[k] >= self.th:     # nessuna pausa: taglio netto
            return self._close(0.0)
        resto_f, resto_p = self.frames[k:], self.probs[k:]
        self.frames, self.probs = self.frames[:k], self.probs[:k]
        t_taglio = self.t0 + k * FRAME_S
        seg = self._close(0.0)
        self.frames, self.probs = resto_f, resto_p
        self.active = True
        self.t0 = t_taglio
        self.speech_frames = sum(1 for q in resto_p if q >= self.th)
        self.sil = 0
        return seg

    def _close(self, t_end: float):
        seg = None
        if self.speech_frames >= self.min_speech and self.frames:
            audio = np.concatenate(self.frames)
            seg = Segment(self.speaker, self.t0, self.t0 + len(audio) / SR, audio)
        self.frames, self.probs, self.active, self.sil, self.speech_frames = [], [], False, 0, 0
        self.pre = []
        return seg


class RientroGate:
    """Anti-rientro: il mic e' "muto" se il loopback, nello stesso istante, e' molto piu' forte (casse -> mic)."""

    def __init__(self, cfg: dict):
        self.margin = cfg["audio"]["anti_rientro_db"]
        self.floor = cfg["audio"]["anti_rientro_min_db"]
        self.mic_db = -120.0
        self.loop_db = -120.0
        self.scartati = 0

    def update(self, mic: np.ndarray, loop: np.ndarray) -> bool:
        """True se il frame del mic puo' essere considerato parlato di Alessandro."""
        a = 0.35  # smussamento: evita di tagliare a pezzi
        self.mic_db = (1 - a) * self.mic_db + a * rms_db(mic) if self.mic_db > -119 else rms_db(mic)
        self.loop_db = (1 - a) * self.loop_db + a * rms_db(loop) if self.loop_db > -119 else rms_db(loop)
        if self.loop_db > self.floor and self.loop_db > self.mic_db + self.margin:
            self.scartati += 1
            return False
        return True
