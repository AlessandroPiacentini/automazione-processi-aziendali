"""RulesEngine: calcoli deterministici, nessun modello. Il tempo e' sempre "tempo media" (secondi dall'inizio della call)."""
from __future__ import annotations

import re
import threading
from dataclasses import dataclass, field

ALESSANDRO = "ALESSANDRO"
LEAD = "LEAD"


def normalizza(testo: str) -> str:
    """Whisper scrive "l 'agente" e "9 .99": riporta il testo a una forma su cui le regex funzionano."""
    t = testo.lower()
    t = re.sub(r"\s*'\s*", "'", t)
    t = re.sub(r"(\d)\s+\.(\d)", r"\1.\2", t)
    t = re.sub(r"\[\?\]", "", t)
    return re.sub(r"\s+", " ", t).strip()


@dataclass
class Alarm:
    t: float
    id: str
    testo: str
    frase: str = ""
    kind: str = "rosso"   # rosso | verde


@dataclass
class ObjectionEvent:
    t: float
    classe: str
    frase: str
    fallback: str


class RulesEngine:
    def __init__(self, cfg: dict):
        self.c = cfg["rules"]
        self.lock = threading.RLock()
        c = self.c
        self.checklist_re = [(x["id"], x["label"], re.compile(x["regex"], re.I)) for x in c["checklist"]]
        self.checklist_done = {x["id"]: False for x in c["checklist"]}
        self.prezzo_re = re.compile(c["prezzo_regex"], re.I)
        self.vietate = [(v["id"], re.compile(v["regex"], re.I), v["allarme"]) for v in c["vietate"]]
        self.acconto_re = re.compile(c["acconto"]["regex"], re.I)
        self.zero_re = re.compile(c["acconto"]["lead_zero_regex"], re.I)
        self.parr_re = re.compile(c["parrucchiere"]["regex"], re.I)
        self.acq_re = re.compile(c["segnale_acquisto"]["regex"], re.I)
        self.obiezioni = [(k, re.compile(v["regex"], re.I), v["fallback"]) for k, v in c["obiezioni"].items()]
        self.passi = [(x["id"], x["label"], x["domanda"], re.compile(x["regex"], re.I)) for x in cfg.get("manuale_passi", [])]
        self.reset()

    # ------------------------------------------------------------------ stato
    def reset(self):
        with self.lock:
            self.now = 0.0
            self.t_start = 0.0
            self.talk = {ALESSANDRO: 0.0, LEAD: 0.0}
            self.frame_s = 512 / 16000
            self.turn_start: float | None = None
            self.turn_last = 0.0
            self.lead_run = 0.0
            self.longest_turn = 0.0
            self.phase_time: dict[str, float] = {}
            self.alarms: list[Alarm] = []
            self.active_alarm: Alarm | None = None
            self.banner_until = 0.0
            self.banner_text = ""
            self.last_zero_t = -1e9
            self.parr_count = 0
            self.price_alarm_done = False
            self.last_obj_t: dict[str, float] = {}
            self.checklist_done = {k: False for k in self.checklist_done}
            self.marks: list[float] = []
            self.sforamento_fired = False
            self.monologo_red_fired = False
            self.pending_events: list = []
            self._last_tick: float | None = None
            self.passi_fatti: dict[str, float] = {}

    def start(self, t0: float = 0.0):
        with self.lock:
            self.reset()
            self.now = self.t_start = t0

    # ------------------------------------------------------------- VAD / tempo
    def on_vad(self, speaker: str, t: float, speech: bool):
        """Chiamato per ogni frame VAD (32 ms) e per canale."""
        with self.lock:
            self.now = max(self.now, t)
            if not speech:
                return
            self.talk[speaker] += self.frame_s
            if speaker == ALESSANDRO:
                if self.turn_start is None:
                    self.turn_start = t
                    self.lead_run = 0.0
                elif self.lead_run < self.c["lead_reset_s"]:
                    self.lead_run = 0.0
                self.turn_last = t
                self.longest_turn = max(self.longest_turn, t - self.turn_start)
            else:
                self.lead_run += self.frame_s
                if self.lead_run >= self.c["lead_reset_s"]:
                    self.turn_start = None

    def tick(self, now: float):
        """Una volta al secondo (o a ogni frame in replay)."""
        with self.lock:
            self.now = max(self.now, now)
            nome, _ = self.fase(now)
            dt = max(0.0, now - self._last_tick) if self._last_tick is not None else 0.0
            self._last_tick = now
            self.phase_time[nome] = self.phase_time.get(nome, 0.0) + dt
            mono = self.monologo(now)
            if mono >= self.c["monologo_rosso_s"] and not self.monologo_red_fired:
                self.monologo_red_fired = True
                self._alarm("monologo", "Fermati e fai una domanda", now)
            if mono < self.c["monologo_giallo_s"]:
                self.monologo_red_fired = False
            if (now - self.t_start) / 60 >= self.c["sforamento_min"] and not self.sforamento_fired:
                self.sforamento_fired = True
                self._alarm("sforamento", f"Sei a {self.c['sforamento_min']} min: chiudi o fissa una data", now)

    # ----------------------------------------------------------------- metriche
    def monologo(self, now: float | None = None) -> float:
        now = self.now if now is None else now
        with self.lock:
            if self.turn_start is None or now - self.turn_last > 6.0:
                return 0.0
            return max(0.0, self.turn_last - self.turn_start)

    def talk_ratio(self) -> float:
        tot = self.talk[ALESSANDRO] + self.talk[LEAD]
        return self.talk[ALESSANDRO] / tot if tot > 0 else 0.0

    def talk_ratio_colore(self) -> str:
        tot = self.talk[ALESSANDRO] + self.talk[LEAD]
        if tot < self.c["talk_ratio_min_s"]:
            return "grigio"
        r = self.talk_ratio()
        if r <= self.c["talk_ratio_green"]:
            return "verde"
        if r <= self.c["talk_ratio_yellow"]:
            return "giallo"
        return "rosso"

    def monologo_colore(self, now: float | None = None) -> str:
        m = self.monologo(now)
        if m >= self.c["monologo_rosso_s"]:
            return "rosso"
        if m >= self.c["monologo_giallo_s"]:
            return "giallo"
        return "verde"

    def fase(self, now: float | None = None) -> tuple[str, str]:
        now = self.now if now is None else now
        minuti = (now - self.t_start) / 60
        if minuti >= self.c["sforamento_min"]:
            return "Sforamento", f"Sei a {self.c['sforamento_min']} min: chiudi o fissa una data"
        for f in self.c["fasi"]:
            if f["da"] <= minuti < f["a"]:
                return f["nome"], f["obiettivo"]
        return "Chiusura", self.c["fasi"][-1]["obiettivo"]

    def fase_colore(self, now: float | None = None) -> str:
        now = self.now if now is None else now
        minuti = (now - self.t_start) / 60
        if minuti >= self.c["sforamento_min"]:
            return "rosso"
        if minuti >= self.c["durata_target_min"]:
            return "giallo"
        return "verde"

    # ------------------------------------------------------------------- testo
    def on_text(self, speaker: str, t_start: float, t_end: float, testo: str):
        """Frase trascritta. Ritorna la lista di (Alarm|ObjectionEvent) generati."""
        out: list = []
        with self.lock:
            self.now = max(self.now, t_end)
            t = normalizza(testo)
            if not t:
                return out
            if speaker == ALESSANDRO:
                out += self._testo_alessandro(t, testo, t_end)
            else:
                out += self._testo_lead(t, testo, t_end)
        return out

    def _testo_alessandro(self, t: str, orig: str, now: float) -> list:
        out: list = []
        for cid, _label, rx in self.checklist_re:
            if not self.checklist_done[cid] and rx.search(t):
                self.checklist_done[cid] = True
        for pid, _l, _d, rx in self.passi:
            if pid not in self.passi_fatti and rx.search(t):
                self.passi_fatti[pid] = now
        # prezzo prima del problema: le prime due voci (costo, riepilogo) non ancora spuntate
        prime_due = [x[0] for x in self.checklist_re[:2]]
        if self.prezzo_re.search(t) and not any(self.checklist_done[i] for i in prime_due):
            if not self.price_alarm_done:
                self.price_alarm_done = True
                out.append(self._alarm("prezzo", self.c["prezzo_allarme"], now, orig))
        for vid, rx, testo in self.vietate:
            if rx.search(t):
                out.append(self._alarm(vid, testo, now, orig))
        if self.acconto_re.search(t) and now - self.last_zero_t <= self.c["acconto_finestra_s"]:
            out.append(self._alarm("acconto_dopo_zero", self.c["acconto"]["allarme"], now, orig))
        n = len(self.parr_re.findall(t))
        if n:
            self.parr_count += n
            if self.parr_count >= 2 and self.parr_count - n < 2:
                out.append(self._alarm("parrucchiere", self.c["parrucchiere"]["allarme"], now, orig))
        return [a for a in out if a is not None]

    def _testo_lead(self, t: str, orig: str, now: float) -> list:
        out: list = []
        if self.zero_re.search(t):
            self.last_zero_t = now
        if self.acq_re.search(t):
            self.banner_until = now + self.c["banner_ttl_s"]
            self.banner_text = self.c["segnale_acquisto"]["banner"]
            a = Alarm(now, "segnale_acquisto", self.banner_text, orig, "verde")
            self.alarms.append(a)
            out.append(a)
        for classe, rx, fb in self.obiezioni:
            if rx.search(t) and now - self.last_obj_t.get(classe, -1e9) >= self.c["obiezione_cooldown_s"]:
                self.last_obj_t[classe] = now
                ev = ObjectionEvent(now, classe, orig, fb)
                self.pending_events.append(ev)
                out.append(ev)
                break
        return out

    def _alarm(self, aid: str, testo: str, now: float, frase: str = "") -> Alarm:
        a = Alarm(now, aid, testo, frase, "rosso")
        self.alarms.append(a)
        self.active_alarm = a
        return a

    # ------------------------------------------------------- manuale di vendita
    def prossimo_passo(self, now: float | None = None):
        """(id, label, domanda) del primo passo del manuale non ancora fatto; None se finiti.
        Con un segnale d'acquisto attivo il prossimo passo e' sempre il pagamento."""
        with self.lock:
            if not self.passi:
                return None
            if self.banner_visibile(now) and "pagamento" not in self.passi_fatti:
                return next((p[:3] for p in self.passi if p[0] == "pagamento"), None)
            for p in self.passi:
                if p[0] not in self.passi_fatti:
                    return p[:3]
            return None

    def manuale_stato(self) -> dict:
        with self.lock:
            return dict(fatti=[p[1] for p in self.passi if p[0] in self.passi_fatti],
                        mancanti=[p[1] for p in self.passi if p[0] not in self.passi_fatti],
                        totale=len(self.passi))

    # --------------------------------------------------------------- per la UI
    def alarm_visibile(self, now: float | None = None) -> Alarm | None:
        now = self.now if now is None else now
        a = self.active_alarm
        if a and now - a.t <= self.c["alert_ttl_s"]:
            return a
        return None

    def banner_visibile(self, now: float | None = None) -> str | None:
        now = self.now if now is None else now
        return self.banner_text if now < self.banner_until else None

    def segna(self, now: float):
        with self.lock:
            self.marks.append(now)

    def snapshot(self, now: float | None = None) -> dict:
        now = self.now if now is None else now
        with self.lock:
            fase, obiettivo = self.fase(now)
            tot = self.talk[ALESSANDRO] + self.talk[LEAD]
            return dict(
                elapsed=now - self.t_start, fase=fase, obiettivo=obiettivo, fase_colore=self.fase_colore(now),
                ratio=self.talk_ratio(), ratio_colore=self.talk_ratio_colore(), talk_tot=tot,
                monologo=self.monologo(now), monologo_colore=self.monologo_colore(now),
                checklist=[(cid, label, self.checklist_done[cid]) for cid, label, _ in self.checklist_re],
                alarm=self.alarm_visibile(now), banner=self.banner_visibile(now),
                target=self.c["durata_target_min"],
                passo=self.prossimo_passo(now), passi_fatti=len(self.passi_fatti), passi_tot=len(self.passi),
            )

    def stats(self) -> dict:
        with self.lock:
            tot = sum(self.talk.values()) or 1.0
            return dict(
                secondi_parlato={"Alessandro": round(self.talk[ALESSANDRO], 1), "Lead": round(self.talk[LEAD], 1)},
                talk_ratio_alessandro=round(self.talk[ALESSANDRO] / tot, 3),
                turno_piu_lungo_alessandro_s=round(self.longest_turn, 1),
                durata_sessione_s=round(self.now - self.t_start, 1),
                durata_per_fase_s={k: round(v, 1) for k, v in self.phase_time.items()},
                allarmi=[dict(t=round(a.t, 1), id=a.id, testo=a.testo, frase=a.frase, tipo=a.kind) for a in self.alarms],
                checklist={cid: self.checklist_done[cid] for cid, _l, _r in self.checklist_re},
                manuale_passi={p[0]: (round(self.passi_fatti[p[0]], 1) if p[0] in self.passi_fatti else None) for p in self.passi},
                momenti_segnati_s=[round(m, 1) for m in self.marks],
            )
