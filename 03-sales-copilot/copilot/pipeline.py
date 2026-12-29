"""Pipeline: frame audio (mic + loopback) -> VAD/segmenti -> STT -> regole -> coach -> UI/sessione.
Il tempo e' "tempo media": frame_index * 32 ms (+ offset). Uguale in diretta e in replay."""
from __future__ import annotations

import collections
import threading
import time

import numpy as np

from .coach import Coach, Suggestion
from .rules import ALESSANDRO, LEAD, Alarm, ObjectionEvent, RulesEngine
from .segmenter import FRAME, FRAME_S, ChannelSegmenter, RientroGate, SileroVad
from .session import SessionRecorder
from .stt import SttWorker, Utterance

FALLBACK_ACQUISTO = "Chiudi ora: manda link e ricevuta, smetti di vendere."


class Pipeline:
    def __init__(self, cfg: dict, lead: str = "lead", sync_stt: bool = False, stt_model=None,
                 log=print, record_wav: bool = True, sessions_dir=None):
        self.cfg = cfg
        self.lead = lead
        self.log = log
        self.sync = sync_stt
        self.record_wav = record_wav
        self.sessions_dir = sessions_dir
        self.rules = RulesEngine(cfg)
        self.gate = RientroGate(cfg)
        self.seg = {ALESSANDRO: ChannelSegmenter(ALESSANDRO, cfg, SileroVad()),
                    LEAD: ChannelSegmenter(LEAD, cfg, SileroVad())}
        self.stt = SttWorker(cfg, self.on_utterance, log, model=stt_model)
        self.coach = Coach(cfg, self.coach_state, self.on_suggestion, log)
        self.rec: SessionRecorder | None = None
        self.running = False
        self.t_offset = 0.0
        self.frame_idx = 0
        self.t = 0.0
        self.suggestion: Suggestion | None = None
        self.utterances: list[Utterance] = []
        self.lock = threading.RLock()
        self.last_tick = 0.0
        self.words_since_periodic = 0
        self.last_periodic = 0.0
        self.last_alarm_msg: str | None = None
        self.passo_sugg: dict[str, float] = {}
        self.stt.start() if not sync_stt else self._init_sync()

    def _init_sync(self):
        # in modalita' sincrona il modello si carica nel thread chiamante
        from .stt import carica_modello
        if self.stt.model is None:
            self.stt.model = carica_modello(self.cfg, self.log)
        self.stt.pronto.set()

    # ------------------------------------------------------------------ sessione
    @property
    def pronto(self) -> bool:
        return self.stt.pronto.is_set() and self.stt.errore is None

    def start_session(self, t_offset: float = 0.0):
        with self.lock:
            self.coach.carica_lead()
            self.coach.riscalda()
            self.rec = SessionRecorder(self.lead, self.sessions_dir, wav=self.record_wav)
            self.rules.start(t_offset)
            self.t_offset = t_offset
            self.frame_idx = 0
            self.t = t_offset
            self.last_tick = t_offset
            self.last_periodic = t_offset
            self.words_since_periodic = 0
            self.utterances.clear()
            self.suggestion = None
            self.passo_sugg.clear()
            for s in self.seg.values():
                s.reset()
            self.running = True
        self.log(f"[sessione] avviata -> {self.rec.dir}")

    def stop_session(self) -> str | None:
        with self.lock:
            if not self.running:
                return None
            self.running = False
        for sp, s in self.seg.items():
            sg = s.flush(self.t)
            if sg:
                self._invia(sg)
        if not self.sync:
            t_wait = time.time()
            while (self.stt.q.qsize() or self.stt.busy) and time.time() - t_wait < 90:
                time.sleep(0.2)
        d = self.rec.finalize(self.rules.stats() | dict(
            stt_ultima_latenza_s=round(self.stt.ultima_latenza, 2), latenza=self.stt.riepilogo_latenza(),
            coach=dict(ok=self.coach.n_ok, fallback=self.coach.n_fallback, timeout=self.coach.n_timeout,
                       ultima_latenza_s=round(self.coach.ultima_latenza, 2)),
            anti_rientro_frame_scartati=self.gate.scartati))
        self.log(f"[sessione] salvata in {d}")
        return str(d)

    def chiudi(self):
        if self.running:
            self.stop_session()
        if not self.sync:
            self.stt.stop(drain=False)

    # --------------------------------------------------------------------- frame
    def process_frame(self, mic: np.ndarray, loop: np.ndarray):
        """Un frame da 512 campioni per canale. Chiamato da un solo thread."""
        if not self.running:
            return
        t = self.t_offset + self.frame_idx * FRAME_S
        self.t = t
        if self.rec:
            self.rec.write_audio(mic, loop)
        gate_open = self.gate.update(mic, loop)
        sp_a, sg_a = self.seg[ALESSANDRO].process(mic, t, gate_open)
        sp_l, sg_l = self.seg[LEAD].process(loop, t, True)
        self.rules.on_vad(ALESSANDRO, t, sp_a)
        self.rules.on_vad(LEAD, t, sp_l)
        for sg in (sg_a, sg_l):
            if sg:
                self._invia(sg)
        self.frame_idx += 1
        if t - self.last_tick >= 1.0:
            self.last_tick = t
            self.rules.tick(t)
            self._periodico(t)

    def _invia(self, sg):
        if self.sync:
            self.stt.elabora(sg)
        else:
            self.stt.submit(sg)

    # ------------------------------------------------------------------ callback
    def on_utterance(self, u: Utterance):
        with self.lock:
            self.utterances.append(u)
            self.words_since_periodic += len(u.text.split())
        if self.rec:
            self.rec.add(u)
        prima = self.rules.prossimo_passo()
        out = self.rules.on_text(u.speaker, u.t_start, u.t_end, u.text)
        now = max(self.t, u.t_end)
        dopo = self.rules.prossimo_passo()
        if dopo and u.speaker == "ALESSANDRO" and (not prima or prima[0] != dopo[0]):
            self._chiedi_passo(now, dopo, f"passo del manuale fatto; ora tocca a: {dopo[1]}")
        for o in out:
            if isinstance(o, ObjectionEvent):
                self.coach.richiedi(now, f"obiezione {o.classe}: \"{o.frase}\"", o.fallback, immediato=True)
                if self.rec:
                    self.rec.event("obiezione", o.t, classe=o.classe, frase=o.frase)
            elif isinstance(o, Alarm):
                self.last_alarm_msg = o.testo
                if self.rec:
                    self.rec.event("allarme", o.t, id=o.id, testo=o.testo, frase=o.frase)
                if o.kind == "verde":
                    self.coach.richiedi(now, "segnale d'acquisto del lead", FALLBACK_ACQUISTO, immediato=True)

    def on_suggestion(self, s: Suggestion):
        cur = self.suggestion
        if cur and cur.testo.strip().lower() == s.testo.strip().lower() and s.t - cur.t < 90:
            return      # stesso suggerimento gia' a schermo
        self.suggestion = s
        if self.rec:
            self.rec.event("suggerimento", s.t, testo=s.testo, perche=s.perche, fonte=s.fonte, priorita=s.priorita)

    def _periodico(self, t: float):
        if t - self.last_periodic < self.cfg["coach"]["periodic_s"]:
            return
        if self.words_since_periodic < self.cfg["coach"]["periodic_min_words"]:
            return
        if not self.coach.backend_disponibile():
            return
        passo = self.rules.prossimo_passo()
        if passo and t - self.passo_sugg.get(passo[0], -1e9) < 90:
            return      # stesso passo suggerito da meno di 90 s: non ripetere
        if passo:
            ok = self._chiedi_passo(t, passo, "controllo periodico")
        else:
            ok = self.coach.richiedi(t, "controllo periodico")
        if ok:
            self.last_periodic = t
            self.words_since_periodic = 0

    def _chiedi_passo(self, now: float, passo, motivo: str) -> bool:
        ok = self.coach.richiedi(now, motivo, fallback=passo[2], manuale=True)
        if ok:
            self.passo_sugg[passo[0]] = now
        return ok

    def segna(self):
        if self.running:
            self.rules.segna(self.t)
            if self.rec:
                self.rec.mark(self.t)

    # -------------------------------------------------------------------- stato
    def coach_state(self) -> dict:
        snap = self.rules.snapshot(self.t)
        da = self.t - 60 * self.cfg["coach"]["context_minutes"]
        with self.lock:
            righe = [f"{u.speaker}: {u.text}" for u in self.utterances if u.t_end >= da]
        return dict(fase=snap["fase"], minuti=snap["elapsed"] / 60, ratio=snap["ratio"], monologo=snap["monologo"],
                    checklist={k: ok for k, _l, ok in snap["checklist"]}, ultimo_allarme=self.last_alarm_msg,
                    trascrizione="\n".join(righe)[-5000:], passo=snap["passo"], manuale=self.rules.manuale_stato())

    def ui_state(self) -> dict:
        snap = self.rules.snapshot(self.t)
        s = self.suggestion
        if s and self.t - s.t > self.cfg["coach"]["suggestion_ttl_s"]:
            s = None
        snap.update(suggerimento=s, running=self.running, pronto=self.pronto, stt_errore=self.stt.errore,
                    stt_coda=self.stt.q.qsize(),
                    llm_ok=(self.coach.ollama_ok if self.cfg["coach"]["backend"] == "ollama"
                            else self.cfg["coach"]["backend"] != "off"))
        return snap
