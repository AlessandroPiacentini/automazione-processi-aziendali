"""Cattura live: microfono + loopback WASAPI dell'uscita predefinita (PyAudioWPatch), due stream separati 16 kHz mono."""
from __future__ import annotations

import threading
import time
from collections import deque

import numpy as np
from scipy.signal import resample_poly
from math import gcd

from .segmenter import FRAME, SR


class _Canale:
    def __init__(self, nome: str):
        self.nome = nome
        self.buf = np.zeros(0, dtype=np.float32)
        self.lock = threading.Lock()
        self.consumati = 0           # campioni 16 kHz gia' consegnati alla pipeline
        self.ultimo_dato = 0.0
        self.rate = 0
        self.canali = 1
        self.stream = None
        self.up = self.down = 1

    def config(self, rate: int, canali: int):
        self.rate, self.canali = rate, canali
        g = gcd(SR, rate)
        self.up, self.down = SR // g, rate // g

    def callback(self, in_data, frame_count, time_info, status):
        import pyaudiowpatch as pa
        x = np.frombuffer(in_data, dtype=np.int16).astype(np.float32) / 32768.0
        if self.canali > 1:
            x = x.reshape(-1, self.canali).mean(axis=1)
        if self.rate != SR:
            x = resample_poly(x, self.up, self.down).astype(np.float32)
        with self.lock:
            self.buf = np.concatenate([self.buf, x])
            self.ultimo_dato = time.time()
        return (None, pa.paContinue)

    def prendi(self, n: int) -> np.ndarray:
        with self.lock:
            out, self.buf = self.buf[:n], self.buf[n:]
        self.consumati += len(out)
        return out


class LiveAudio:
    def __init__(self, cfg: dict, pipe, log=print):
        self.cfg, self.pipe, self.log = cfg, pipe, log
        self.mic = _Canale("mic")
        self.loop = _Canale("loopback")
        self.pa = None
        self.thread: threading.Thread | None = None
        self.attivo = False
        self.info = ""

    # ------------------------------------------------------------------ device
    def _trova_device(self):
        import pyaudiowpatch as pyaudio
        self.pa = pyaudio.PyAudio()
        wasapi = self.pa.get_host_api_info_by_type(pyaudio.paWASAPI)
        a = self.cfg["audio"]
        # microfono
        if a.get("mic_device") is not None:
            mic = self.pa.get_device_info_by_index(int(a["mic_device"]))
        else:
            mic = self.pa.get_device_info_by_index(wasapi["defaultInputDevice"])
        # loopback dell'uscita predefinita
        if a.get("loopback_device") is not None:
            lb = self.pa.get_device_info_by_index(int(a["loopback_device"]))
        else:
            out = self.pa.get_device_info_by_index(wasapi["defaultOutputDevice"])
            lb = None
            if not out.get("isLoopbackDevice"):
                for d in self.pa.get_loopback_device_info_generator():
                    if out["name"] in d["name"]:
                        lb = d
                        break
            if lb is None:
                lb = next(self.pa.get_loopback_device_info_generator())
        return mic, lb

    def start(self):
        import pyaudiowpatch as pyaudio
        if self.attivo:
            return
        mic, lb = self._trova_device()
        for canale, dev in ((self.mic, mic), (self.loop, lb)):
            rate = int(dev["defaultSampleRate"])
            ch = max(1, int(dev["maxInputChannels"]))
            canale.config(rate, ch)
            canale.stream = self.pa.open(format=pyaudio.paInt16, channels=ch, rate=rate, input=True,
                                         input_device_index=dev["index"], frames_per_buffer=int(rate * 0.02),
                                         stream_callback=canale.callback)
        self.info = f"mic: {mic['name']} | loopback: {lb['name']}"
        self.log(f"[audio] {self.info}")
        t0 = time.time()
        self.mic.consumati = self.loop.consumati = 0
        self.attivo = True
        self.thread = threading.Thread(target=self._loop, args=(t0,), daemon=True, name="audio")
        self.thread.start()

    def stop(self):
        self.attivo = False
        if self.thread:
            self.thread.join(timeout=3)
        for c in (self.mic, self.loop):
            try:
                if c.stream:
                    c.stream.stop_stream()
                    c.stream.close()
            except Exception:  # noqa: BLE001
                pass
            c.stream = None
        if self.pa:
            try:
                self.pa.terminate()
            except Exception:  # noqa: BLE001
                pass
            self.pa = None

    # ------------------------------------------------------------------ pompa
    def _riempi_silenzio(self, c: _Canale, t0: float):
        """Il loopback WASAPI non produce dati quando non esce audio: allinea al tempo reale con zeri."""
        target = int((time.time() - t0 - 0.15) * SR)
        mancano = target - (c.consumati + len(c.buf))
        if mancano > SR * 0.12 and time.time() - c.ultimo_dato > 0.12:
            with c.lock:
                c.buf = np.concatenate([c.buf, np.zeros(mancano, dtype=np.float32)])

    def _loop(self, t0: float):
        while self.attivo:
            time.sleep(0.03)
            self._riempi_silenzio(self.mic, t0)
            self._riempi_silenzio(self.loop, t0)
            n = min(len(self.mic.buf), len(self.loop.buf)) // FRAME
            for _ in range(n):
                m = self.mic.prendi(FRAME)
                l = self.loop.prendi(FRAME)
                if len(m) < FRAME or len(l) < FRAME:
                    break
                self.pipe.process_frame(m, l)

    def livelli(self) -> tuple[float, float]:
        """(db mic, db loopback) dell'ultimo buffer, per diagnostica."""
        from .segmenter import rms_db
        return rms_db(self.mic.buf[-1600:]), rms_db(self.loop.buf[-1600:])
