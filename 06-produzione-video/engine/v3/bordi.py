"""Stadio 4 — UN solo motore dei bordi (lezioni e verticali).

Input : ascolto.json (parole allineate + profilo d'energia) e intervalli IN INDICI DI PAROLA da tenere
        [[i0, i1], …] (estremi inclusi). Mai tempi: i tempi li decide questo modulo.
Output: segmenti in secondi della sorgente [{in, out}] + report dei bordi (flag, livelli) per il QC.

Regole (config.json → "bordi", "tratti", pause per profilo):
- FINE  = fine allineata dell'ultima parola tenuta, estesa finché c'è voce (rumore + 6 dB, i respiri non contano),
          stop dopo 60 ms sotto soglia, al massimo +0,40 s; + coda 40 ms.
- INIZIO = inizio allineato della prima parola tenuta, indietro fino al silenzio (max 0,15 s); − 20 ms.
- Rifinitura: minimo di energia entro ±60 ms, poi zero-crossing entro ±5 ms.
- CLAMP RIGIDO: un bordo non entra mai in una parola (tenuta o scartata), né in una `voce_non_trascritta`.
  Se tra due parole attaccate non c'è silenzio pulito → taglio al minimo di energia nella finestra consentita
  e flag `coarticolazione` (lo decide l'umano o lo stadio Decisione).
- Pause interne: silenzio > soglia (o respiro) ridotto al valore target; i respiri tra le frasi spariscono.

Uso:  python engine/v3/bordi.py PROGETTO intervalli.json [--piano verticale2.json]
"""
import argparse
import re
import sys
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).parent))
import comune as C


class Ascolto:
    """Vista comoda su ascolto.json: parole, profilo dB, tratti."""

    def __init__(self, d: dict, cfg: dict):
        self.d, self.cfg = d, cfg
        self.parole = d["parole"]
        self.db = np.asarray(d["db"], dtype=np.float32)
        self.t0, self.passo, self.floor = d["t0"], d["passo"], d["rumore_db"]
        self.tratti = C.rivaluta_tratti(d["tratti"], d["parole"], d["rumore_db"])
        self._x = None
        # p90 del livello della voce (frame dentro le parole) e soglia dei tagli relativa ad essa: la stessa regola del QC
        mask = np.zeros(len(self.db), dtype=bool)
        for w in self.parole:
            mask[max(0, int((w["s"] - self.t0) / self.passo)):int((w["e"] - self.t0) / self.passo) + 1] = True
        self.p90_voce = float(np.percentile(self.db[mask], 90)) if mask.any() else float(np.percentile(self.db, 90))
        self.soglia_taglio = self.p90_voce - float(cfg["qc"].get("taglio_sotto_voce_db", 28.0))
        self.quieto_attivo = bool(cfg["bordi"].get("cerca_taglio_quieto", False))
        # frame "vicini a una voce intonata" (±80 ms): fuori da lì il rumore sopra il fondo è respiro/fruscio, non voce
        v = (np.frombuffer(d["voiced"].encode(), dtype=np.uint8) - 48) if d.get("voiced") else np.ones(len(self.db), dtype=np.uint8)
        self.vicino_voce = np.convolve(v[:len(self.db)].astype(np.float32), np.ones(17, dtype=np.float32), mode="same") > 0

    def f(self, t: float) -> int:
        return int(min(max(round((t - self.t0) / self.passo), 0), len(self.db) - 1))

    def t(self, f: int) -> float:
        return self.t0 + f * self.passo

    @property
    def fine(self) -> float:
        return self.t0 + len(self.db) * self.passo

    def onda(self):
        if self._x is None:
            self._x, self.sr = C.leggi_wav(self.d["wav"])
        return self._x

    def in_tratto(self, t: float, tipo: str):
        for tr in self.tratti:
            if tr["tipo"] == tipo and tr["s"] <= t <= tr["e"]:
                return tr
        return None

    def tratti_in(self, a: float, b: float, tipo: str):
        return [tr for tr in self.tratti if tr["tipo"] == tipo and tr["e"] > a and tr["s"] < b]

    def voce(self, f: int) -> bool:
        """Frame con voce: sopra rumore + soglia, e non dentro un respiro."""
        soglia = self.floor + self.cfg["bordi"]["fine_sopra_rumore_db"]
        if self.quieto_attivo:  # lezioni: il rumore tra le parole (-55...-65 dB) è sopra "fondo + 6 dB" ma non è voce
            soglia = max(soglia, self.soglia_taglio)
        return bool(self.db[f] > soglia) \
            and bool(self.vicino_voce[min(f, len(self.vicino_voce) - 1)]) and self.in_tratto(self.t(f), "respiro") is None


def trova_frase(A: Ascolto, frase: str, t_da: float = 0.0, t_a: float = 1e9, ultima: bool = False):
    """Indici (i0, i1) della prima (o ultima) occorrenza della frase tra le parole in [t_da, t_a]."""
    def n(s):
        return re.sub(r"[^\w']", "", s.lower().replace("’", "'"))
    target = [n(w) for w in frase.split() if n(w)]
    ws = [(w["i"], n(w["w"])) for w in A.parole if t_da <= w["s"] <= t_a]
    trovati = []
    for k in range(len(ws) - len(target) + 1):
        if all(ws[k + m][1] == target[m] for m in range(len(target))):
            trovati.append((ws[k][0], ws[k + len(target) - 1][0]))
    if not trovati:
        raise ValueError(f"frase non trovata: {frase!r} in [{t_da}, {t_a}]")
    return trovati[-1] if ultima else trovati[0]


# ------------------------------------------------------------------ bordi singoli

def _argmin_vicino(A: Ascolto, a: float, b: float, vicino_a: float, tol_db: float = 0.5) -> float:
    """Tempo del minimo di energia in [a, b]; tra i minimi quasi pari (entro `tol_db`) il più vicino a `vicino_a`."""
    fa, fb = A.f(a), A.f(b)
    if fb <= fa:
        return a
    seg = A.db[fa:fb + 1]
    ok = np.nonzero(seg <= seg.min() + tol_db)[0] + fa
    best = min(ok, key=lambda f: abs(A.t(f) - vicino_a))
    return A.t(int(best))


def _zero_crossing(A: Ascolto, t: float, lo: float, hi: float) -> float:
    """Zero-crossing più vicino a t entro ±zero_crossing_s, sempre dentro [lo, hi]."""
    x, sr = A.onda(), A.d.get("sr", 16000)
    w = A.cfg["bordi"]["zero_crossing_s"]
    a, b = max(t - w, lo), min(t + w, hi)
    i0, i1 = int((a - A.t0) * sr), int((b - A.t0) * sr)
    if i1 - i0 < 2 or i0 < 0 or i1 >= len(x):
        return t
    s = np.sign(x[i0:i1 + 1])
    zc = np.nonzero(s[:-1] * s[1:] < 0)[0]
    if len(zc) == 0:
        return t
    tz = A.t0 + (i0 + zc) / sr
    return float(tz[np.argmin(np.abs(tz - t))])


def livello_taglio(A: Ascolto, t: float, lato: str) -> float:
    """Livello RMS (dB) vicino a un taglio, sul segnale: ultimi 30 ms prima, meno gli ultimi 5 (lato 'out'), o primi 12 ms
    dopo (lato 'in'). Stessa misura del QC (che la fa sul finale): un attacco netto subito dopo il taglio non conta."""
    x, sr = A.onda(), A.d.get("sr", 16000)
    a, b = (t - 0.03, t - 0.005) if lato == "out" else (t, t + 0.012)
    seg = x[max(0, int((a - A.t0) * sr)):max(1, int((b - A.t0) * sr))]
    return float(10 * np.log10(np.mean(seg.astype(np.float64) ** 2) + 1e-10)) if len(seg) else -100.0


def taglio_quieto(A: Ascolto, t: float, lo: float, hi: float, lato: str, hi2: float = None) -> float:
    """Se il livello al taglio supera la soglia (parlato − taglio_sotto_voce_db) cerca, dentro la finestra consentita
    [lo, hi], il punto più vicino che la rispetta: il motore taglia dove il QC non troverà voce. Se non c'è, un secondo
    tentativo fino a `hi2` (può entrare nel respiro: meglio pochi ms di respiro quieto che la coda della parola).
    Se non c'è nemmeno così, resta t."""
    if not A.quieto_attivo or livello_taglio(A, t, lato) <= A.soglia_taglio:
        return t
    for limite, ammetti_respiro in ((hi, False), (hi2, True)):
        if limite is None or limite <= lo:
            continue
        for u in sorted(np.arange(lo, limite + 1e-9, A.passo), key=lambda u: abs(u - t)):
            if livello_taglio(A, u, lato) <= A.soglia_taglio and A.in_tratto(u, "voce_non_trascritta") is None                     and (ammetti_respiro or A.in_tratto(u, "respiro") is None):
                return float(u)
    return t


def _pausa_quieta(A: Ascolto, a: float, b: float, min_s: float = 0.04) -> bool:
    """C'è, tra a e b, una pausa di almeno `min_s` con livello sotto la soglia dei tagli?"""
    run, need = 0, int(round(min_s / A.passo))
    for f in range(A.f(a), A.f(b) + 1):
        run = run + 1 if A.db[f] <= A.soglia_taglio else 0
        if run >= need:
            return True
    return False


def fine_voce(A: Ascolto, k: int, lim: float):
    """Dove finisce davvero la voce dopo la parola k, senza superare `lim`. → (t_fine_voce, attaccata)"""
    bc = A.cfg["bordi"]
    e = A.parole[k]["e"]
    stop = int(round(bc["fine_stop_s"] / A.passo))
    tmax = min(e + bc["fine_estensione_max_s"], lim)
    last, quiet, f = e, 0, A.f(e)
    while A.t(f) < tmax and f < len(A.db) - 1:
        if A.voce(f):
            last, quiet = A.t(f + 1), 0
        else:
            quiet += 1
            if quiet >= stop:
                return last, False
        f += 1
    # scansione finita senza il silenzio richiesto: attaccata se la voce arriva fino al limite
    return last, last >= tmax - 2 * A.passo


def inizio_voce(A: Ascolto, k: int, lim: float):
    """Dove inizia davvero la voce della parola k (attacco della consonante), senza scendere sotto `lim`."""
    bc = A.cfg["bordi"]
    s = A.parole[k]["s"]
    # se la voce continua oltre il tetto (config: inizio_indietro_max_voce_s per le lezioni) si continua a cercare il
    # silenzio: tagliare in mezzo alla voce è peggio che includere qualche decimo di secondo di troppo
    tmin = max(s - bc.get("inizio_indietro_max_voce_s", bc["inizio_indietro_max_s"]), lim)
    f, onset = A.f(s), s
    if not A.voce(f):  # l'allineamento cade già nel silenzio: l'attacco è questo
        return s, False
    # lezioni: un fotogramma più quieto dentro una parola (chiusura di consonante) non è il silenzio prima dell'attacco;
    # serve una pausa di almeno inizio_silenzio_min_s
    run = int(round(bc.get("inizio_silenzio_min_s", 0.0) / A.passo)) if A.quieto_attivo else 0
    while A.t(f) > tmin and f > 0:
        if not A.voce(f - 1):
            if run <= 1 or all(not A.voce(g) for g in range(max(0, f - run), f)):
                return A.t(f), False
        f -= 1
    return A.t(f), A.t(f) <= lim + 2 * A.passo


def bordo_fine(A: Ascolto, k: int, lim_sup: float):
    """Fine del segmento che chiude sulla parola k. → (t, flag|None, t_fine_voce)"""
    bc = A.cfg["bordi"]
    e = A.parole[k]["e"]
    vend, attaccata = fine_voce(A, k, lim_sup)
    flag = None
    lo = e  # limite basso del taglio: la fine allineata (ma se è sovrapposta alla parola dopo non è affidabile)
    if attaccata or e >= lim_sup - 2 * A.passo:
        # parole attaccate: i confini CTC possono sovrapporsi (la fine è spesso troppo tardi). Il taglio va nel
        # primo calo di energia credibile, vicino alla fine data da whisper se cade in finestra.
        # Il taglio va nell'ULTIMO calo di energia prima della parola successiva (una parola come "to|ken" ha un calo
        # interno: tagliare lì la mozza). Provato su T1 e sul collaudo: il tempo di whisper come guida era peggio.
        a = max(e - 0.40, A.parole[k]["s"] + 0.05)
        b = lim_sup
        if b - a < A.passo:
            a = max(A.parole[k]["s"], b - 0.1)
        t = _argmin_vicino(A, a, b, b, tol_db=6.0)
        vend, lo = t, min(a, e)
        flag = "coarticolazione"
    else:
        t = min(vend + bc["fine_coda_s"], lim_sup)
        a, b = max(e, vend, t - bc["minimo_energia_s"]), min(lim_sup, t + bc["minimo_energia_s"])
        if b > a:
            t = _argmin_vicino(A, a, b, t)
    t = _zero_crossing(A, t, lo, lim_sup)
    vnt = A.in_tratto(t, "voce_non_trascritta")
    if vnt:
        t = max(lo, vnt["s"] - 0.01)
        flag = "voce_non_trascritta_vicina"
    # un taglio dentro un respiro ne lascia un pezzo udibile: lo si porta prima del respiro
    for rs in A.tratti_in(t - 0.03, t + 0.005, "respiro"):
        if rs["s"] - 0.01 >= lo:
            t = rs["s"] - 0.01
            break
    hi_q = lim_sup
    for rs in A.tratti_in(e, lim_sup, "respiro"):  # non oltre l'inizio di un respiro che segue la parola
        hi_q = min(hi_q, rs["s"] - 0.005)
        break
    t = taglio_quieto(A, t, max(lo, e), max(hi_q, max(lo, e)), "out", hi2=min(lim_sup, hi_q + 0.08))
    return min(max(t, lo), lim_sup), flag, vend


def bordo_inizio(A: Ascolto, k: int, lim_inf: float):
    """Inizio del segmento che apre sulla parola k. → (t, flag|None, t_inizio_voce)"""
    bc = A.cfg["bordi"]
    s = A.parole[k]["s"]
    vstart, attaccata = inizio_voce(A, k, lim_inf)
    flag = None
    # Il CTC ritarda spesso l'attacco di una parola (es. "Prendi": voce da 38,35, allineata a 38,68). Una voce non
    # trascritta che precede la parola entro 0,20 s è quasi sempre la sua testa: si include (flag testa_incerta,
    # se invece era un intercalare il QC lo vede come parola in più).
    if not attaccata:
        for tr in sorted(A.tratti_in(lim_inf, vstart, "voce_non_trascritta"), key=lambda t: -t["e"]):
            if vstart - tr["e"] <= 0.20 and tr["e"] - tr["s"] <= 0.6 and tr["s"] >= lim_inf:
                if A.quieto_attivo and _pausa_quieta(A, tr["e"], vstart + 0.08):  # la pausa può proseguire oltre l'inizio CTC
                    continue  # lezioni: una pausa vera (≥ 40 ms) li separa → è un'altra cosa (un intercalare), non la testa
                vstart, flag = tr["s"], "testa_incerta"
                break
    hi = s  # limite alto del taglio
    if attaccata or s <= lim_inf + 2 * A.passo:
        sw = A.parole[k].get("s_whisper", s)
        lo_w = lim_inf
        if s <= lim_inf + 2 * A.passo:  # sovrapposta alla parola prima: gli estremi CTC non sono affidabili, finestra ±
            lo_w, hi = max(A.t0, s - 0.15), s + 0.12
        t = _argmin_vicino(A, lo_w, hi, max(lim_inf, lo_w), tol_db=6.0)  # primo calo dopo la parola precedente
        vstart, lim_inf = t, lo_w
        flag = "coarticolazione"
    else:
        t = max(vstart - bc["inizio_anticipo_s"], lim_inf)
        a, b = max(lim_inf, t - bc["minimo_energia_s"]), min(vstart, t + bc["minimo_energia_s"])
        if b > a:
            t = _argmin_vicino(A, a, b, t)
    t = _zero_crossing(A, t, lim_inf, hi)
    vnt = A.in_tratto(t, "voce_non_trascritta")
    if vnt and flag != "testa_incerta":
        t = min(hi, vnt["e"] + 0.01)
        flag = "voce_non_trascritta_vicina"
    for rs in A.tratti_in(t - 0.005, t + 0.03, "respiro"):
        if rs["e"] + 0.01 <= hi:
            t = rs["e"] + 0.01
            break
    lo_q = lim_inf
    for rs in A.tratti_in(lim_inf, s, "respiro"):  # non prima della fine di un respiro che precede la parola
        lo_q = max(lo_q, rs["e"] + 0.005)
    t = taglio_quieto(A, t, min(lo_q, hi), hi, "in")
    return max(min(t, hi), lim_inf), flag, vstart


# ------------------------------------------------------------------ costruzione

def unisci_intervalli(intervalli):
    out = []
    for a, b in sorted(map(tuple, intervalli)):
        if out and a <= out[-1][1] + 1:
            out[-1][1] = max(out[-1][1], b)
        else:
            out.append([a, b])
    return out


def _griglia(A, x0, x1, lo, hi, fps):
    """Porta in/out sulla griglia dei fotogrammi (come fanno i renderer): così audio e video hanno la stessa durata.
    Tra i due fotogrammi vicini si prende quello con meno energia (l'attacco di una parola scartata può cominciare
    prima del suo inizio allineato), sempre dentro [lo, hi]."""
    import math

    def livello(t):
        return float(A.db[A.f(t)])

    def scegli(x, vicini, preferisci, lato):
        ok = [t for t in vicini if lo - 1e-6 <= t <= hi + 1e-6]
        if not ok:
            return x
        # prima si evitano i respiri (un taglio dentro un respiro ne lascia un pezzo), poi il livello più basso, poi l'esterno
        viol = (lambda t, lato: 1 if livello_taglio(A, t, lato) > A.soglia_taglio else 0) if A.quieto_attivo else (lambda t, lato: 0)
        return min(ok, key=lambda t: (viol(t, lato), 1 if A.in_tratto(t, "respiro") else 0, round(livello(t) / 3.0), 0 if t == preferisci else 1))
    a = scegli(x0, [math.floor(x0 * fps + 1e-6) / fps, math.ceil(x0 * fps - 1e-6) / fps], math.floor(x0 * fps + 1e-6) / fps, "in")
    b = scegli(x1, [math.floor(x1 * fps + 1e-6) / fps, math.ceil(x1 * fps - 1e-6) / fps], math.ceil(x1 * fps - 1e-6) / fps, "out")
    return a, max(b, a + 1 / fps)


def costruisci(ascolto, intervalli, profilo: str = None) -> dict:
    """Intervalli di parole da tenere → segmenti in secondi + report."""
    d = C.carica_json(ascolto) if isinstance(ascolto, (str, Path)) else ascolto
    cfg = C.carica_config(profilo or d.get("profilo", "verticali"))
    A = Ascolto(d, cfg)
    P = A.parole
    coda, ant = cfg["bordi"]["fine_coda_s"], cfg["bordi"]["inizio_anticipo_s"]
    soglia, target = cfg["pausa_soglia_s"], cfg["pausa_target_s"]
    segmenti, bordi, avvisi = [], [], []
    for a, b in unisci_intervalli(intervalli):
        lim_inf = P[a - 1]["e"] if a > 0 else A.t0
        lim_sup = P[b + 1]["s"] if b + 1 < len(P) else A.fine
        t_in, fl_in, _ = bordo_inizio(A, a, lim_inf)
        t_out, fl_out, _ = bordo_fine(A, b, lim_sup)
        # pause interne: dove il silenzio supera la soglia (o c'è un respiro) il segmento si divide
        tagli_interni = []
        # eventi di voce nel range: le parole tenute e le voci non trascritte (che non si tagliano mai, ma intorno
        # a cui il silenzio si riduce comunque: prima un vuoto con una voce dentro restava intero)
        ev = [("p", k, P[k]["s"], P[k]["e"]) for k in range(a, b + 1)]
        for tr in A.tratti:
            if tr["tipo"] == "voce_non_trascritta" and P[a]["s"] <= tr["s"] and tr["e"] <= P[b]["e"]:
                ev.append(("v", -1, tr["s"], tr["e"]))
                avvisi.append({"tipo": "voce_non_trascritta_tenuta", "t": tr["s"], "e": tr["e"]})
        ev.sort(key=lambda x: x[2])
        for x, y in zip(ev[:-1], ev[1:]):
            ve = fine_voce(A, x[1], y[2])[0] if x[0] == "p" else x[3]
            vs = inizio_voce(A, y[1], x[3])[0] if y[0] == "p" else y[2]
            if vs <= ve:
                continue
            sil = vs - ve
            resp = A.tratti_in(x[3], y[2], "respiro")
            if sil > soglia or (resp and sil > 2 * coda):
                p = max(target / 2, coda)
                o, i = ve + p, vs - max(target / 2, ant)
                if resp:
                    o, i = min(o, resp[0]["s"]), max(i, resp[-1]["e"])
                if i > o + A.passo:
                    hi_o = min(i - 0.02, resp[0]["s"] - 0.005 if resp else vs)
                    o = taglio_quieto(A, o, ve, max(hi_o, ve), "out", hi2=min(i - 0.02, hi_o + 0.08))
                    lo_i = max(o + 0.02, resp[-1]["e"] + 0.005 if resp else ve)
                    i = taglio_quieto(A, i, min(lo_i, vs), vs, "in")
                    o = _zero_crossing(A, o, ve, vs)
                    i = _zero_crossing(A, i, ve, vs)
                    tagli_interni.append((x[1], o, i, "respiro" if resp else "pausa", ve, vs))
        pezzi, cur, lo = [], t_in, lim_inf
        for k, o, i, motivo, ve, vs in tagli_interni:
            pezzi.append((cur, o, lo, vs)); cur, lo = i, ve
        pezzi.append((cur, t_out, lo, lim_sup))
        for n, (x0, x1, lo_, hi_) in enumerate(pezzi):
            x0, x1 = _griglia(A, x0, x1, lo_, hi_, cfg["bordi"]["fps_griglia"])
            segmenti.append({"in": round(x0, 4), "out": round(x1, 4)})
        bordi.append({"tipo": "inizio", "parola": a, "t": round(t_in, 3), "flag": fl_in})
        for k, o, i, motivo, _ve, _vs in tagli_interni:
            bordi.append({"tipo": motivo, "parola": k, "t": round(o, 3), "t_dopo": round(i, 3), "flag": None})
        bordi.append({"tipo": "fine", "parola": b, "t": round(t_out, 3), "flag": fl_out})
    # report per i tagli (giunzioni tra segmenti consecutivi) in tempo del montato
    tagli, t_out_cum = [], 0.0
    for n, s in enumerate(segmenti):
        t_out_cum += s["out"] - s["in"]
        if n + 1 < len(segmenti):
            prima, dopo = s["out"], segmenti[n + 1]["in"]
            fl = [x["flag"] for x in bordi if x["flag"] and (abs(x["t"] - prima) < 0.04 or abs(x.get("t_dopo", x["t"]) - dopo) < 0.04 or abs(x["t"] - dopo) < 0.04)]
            tagli.append({"t_montato": round(t_out_cum, 3), "src_out": prima, "src_in": dopo,
                          "flag": fl[0] if fl else None,
                          "db_prima": round(float(A.db[A.f(prima - 0.03):A.f(prima) + 1].max()), 1),
                          "db_dopo": round(float(A.db[A.f(dopo):A.f(dopo + 0.03) + 1].max()), 1)})
    attese = [{"i": w["i"], "w": w["w"], "conf": w["conf"]} for a, b in unisci_intervalli(intervalli) for w in P[a:b + 1]]
    return {"profilo": cfg["profilo"], "rumore_db": A.floor, "intervalli": unisci_intervalli(intervalli),
            "segmenti": segmenti, "bordi": bordi, "tagli": tagli, "attese": attese, "avvisi": avvisi,
            "durata_montato": round(t_out_cum, 3)}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("progetto")
    ap.add_argument("intervalli", help="JSON: [[i0,i1], …] indici di parola")
    ap.add_argument("--piano", help="verticale2.json / montaggio.json da aggiornare (chiave 'segmenti'; backup .prima_v3.json)")
    a = ap.parse_args()
    prj = C.percorso_progetto(a.progetto)
    res = costruisci(prj / "ascolto.json", C.carica_json(a.intervalli))
    C.salva_json(res, prj / "bordi.json")
    if a.piano:
        pf = prj / a.piano
        piano = C.carica_json(pf)
        C.salva_json(piano, pf.with_suffix(".prima_v3.json"))
        piano["segmenti"] = res["segmenti"]
        C.salva_json(piano, pf)
    n_fl = sum(1 for t in res["tagli"] if t["flag"])
    print(f"bordi.json: {len(res['segmenti'])} segmenti, {res['durata_montato']} s, {n_fl} tagli con flag, {len(res['avvisi'])} avvisi")


if __name__ == "__main__":
    main()
