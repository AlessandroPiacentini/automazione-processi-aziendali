"""Analisi della trascrizione: pause, marcatori, riprese ripetute, intercalari, confronto con lo script."""
from __future__ import annotations

import difflib
import re
import unicodedata

MARCATORI = [
    r"\bblocco\s+\w+", r"\bciak\b", r"\btaglia(?:mo|re)?\b", r"\brifaccio\b", r"\brifacciamo\b",
    r"\bricomincio\b", r"\briparto\b", r"\bripeto\b", r"\bscusa(?:te)?\b", r"\bno aspetta\b",
    r"\bstop\b", r"\bda capo\b", r"\bregistrazione\b",
]
INTERCALARI = {"ehm", "eh", "ehh", "ehmm", "mmm", "mm", "uhm", "em", "emm", "ah"}


def norm(w: str) -> str:
    w = unicodedata.normalize("NFKD", w.lower())
    w = "".join(c for c in w if not unicodedata.combining(c))
    return re.sub(r"[^\w']", "", w)


def flatten(trascrizione: dict) -> list:
    words = []
    for s in trascrizione["segments"]:
        for w in s.get("words", []):
            t = w["word"].strip()
            if not t:
                continue
            words.append({"w": t, "n": norm(t), "s": round(w["start"], 3), "e": round(w["end"], 3),
                          "p": round(w.get("prob", 1.0), 3)})
    for i, w in enumerate(words):
        w["i"] = i
    return words


def frasi(words: list, pausa: float = 0.45, silenzi: list | None = None, min_sil: float = 0.3) -> list:
    """Raggruppa le parole in 'frasi' separate da pause (dalle parole o dai silenzi reali dell'audio)
    o da punteggiatura forte. Whisper tende ad allungare le parole sopra le pause: i silenzi dell'audio
    sono più affidabili."""
    sil = [s for s in (silenzi or []) if s["a"] - s["da"] >= min_sil]
    out, cur = [], []
    for i, w in enumerate(words):
        if cur:
            prev = words[i - 1]
            gap = w["s"] - prev["e"]
            mid_prev = (prev["s"] + prev["e"]) / 2
            mid_cur = (w["s"] + w["e"]) / 2
            sil_tra = any(mid_prev < (s["da"] + s["a"]) / 2 < mid_cur for s in sil)
            if gap >= pausa or sil_tra or prev["w"].endswith((".", "?", "!")):
                out.append(cur)
                cur = []
        cur.append(w)
    if cur:
        out.append(cur)
    res = []
    for k, f in enumerate(out):
        gap_dopo = (out[k + 1][0]["s"] - f[-1]["e"]) if k + 1 < len(out) else None
        if k + 1 < len(out):
            a_, b_ = f[-1]["s"], out[k + 1][0]["e"]
            ss = [s["a"] - s["da"] for s in sil if a_ < (s["da"] + s["a"]) / 2 < b_]
            if ss:
                gap_dopo = max(gap_dopo, max(ss))
        res.append({"id": k, "da": f[0]["s"], "a": f[-1]["e"], "i0": f[0]["i"], "i1": f[-1]["i"],
                    "testo": " ".join(x["w"] for x in f), "pausa_dopo": round(gap_dopo, 2) if gap_dopo else None})
    return res


def marcatori(words: list) -> list:
    testo = " ".join(w["n"] for w in words)
    res = []
    # mappa offset carattere -> indice parola
    offs, pos = [], 0
    for w in words:
        offs.append(pos)
        pos += len(w["n"]) + 1
    for pat in MARCATORI:
        for m in re.finditer(pat, testo):
            i = max(k for k, o in enumerate(offs) if o <= m.start())
            j = max(k for k, o in enumerate(offs) if o <= max(m.start(), m.end() - 1))
            res.append({"tipo": "marcatore", "testo": m.group(0), "da": words[i]["s"], "a": words[j]["e"],
                        "i0": i, "i1": j})
    return sorted(res, key=lambda r: r["da"])


def intercalari(words: list) -> list:
    return [{"tipo": "intercalare", "testo": w["w"], "da": w["s"], "a": w["e"], "i0": w["i"], "i1": w["i"]}
            for w in words if w["n"] in INTERCALARI]


def riprese(fr: list, words: list, finestra: int = 3) -> list:
    """Frase che ricomincia come una delle precedenti (entro 'finestra' frasi): la precedente è una ripresa scartata."""
    res = []
    for k, f in enumerate(fr):
        a = [w["n"] for w in words[f["i0"]:f["i1"] + 1]][:6]
        if len(a) < 2:
            continue
        for j in range(max(0, k - finestra), k):
            g = fr[j]
            b = [w["n"] for w in words[g["i0"]:g["i1"] + 1]][:6]
            n = min(len(a), len(b), 5)
            if n < 2:
                continue
            ratio = difflib.SequenceMatcher(None, a[:n], b[:n]).ratio()
            if ratio >= 0.6 and a[0] == b[0]:
                res.append({"tipo": "ripresa", "scartare_frasi": list(range(j, k)), "da": g["da"], "a": fr[k - 1]["a"],
                            "testo_scartato": " | ".join(fr[x]["testo"] for x in range(j, k)),
                            "ripresa_buona": f["testo"], "somiglianza": round(ratio, 2)})
                break
    return res


def parole_incerte(words: list, soglia: float = 0.45) -> list:
    return [{"tipo": "incerta", "testo": w["w"], "da": w["s"], "a": w["e"], "prob": w["p"]}
            for w in words if w["p"] < soglia and w["n"] not in INTERCALARI]


def confronto_script(words: list, script: str) -> dict:
    """Allinea parlato e script parola per parola; restituisce i pezzi di script non detti e il parlato fuori script."""
    sw = [norm(x) for x in re.findall(r"\S+", script)]
    sw = [x for x in sw if x]
    pw = [w["n"] for w in words]
    sm = difflib.SequenceMatcher(None, sw, pw, autojunk=False)
    mancanti, extra = [], []
    raw = re.findall(r"\S+", script)
    raw = [r for r in raw if norm(r)]
    for op, a0, a1, b0, b1 in sm.get_opcodes():
        if op in ("delete", "replace") and a1 - a0 >= 4:
            mancanti.append({"script": " ".join(raw[a0:a1]),
                             "vicino_a": words[min(b0, len(words) - 1)]["s"] if words else 0})
        if op in ("insert", "replace") and b1 - b0 >= 4:
            extra.append({"parlato": " ".join(w["w"] for w in words[b0:b1]), "da": words[b0]["s"],
                          "a": words[b1 - 1]["e"]})
    return {"copertura_script": round(sm.ratio(), 3), "script_non_detto": mancanti, "fuori_script": extra}
