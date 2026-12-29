"""Allineamento forzato dei confini parola (CTC wav2vec2 italiano). Gira col Python di SISTEMA
(torch+torchaudio+transformers), come sottoprocesso di ascolto.py, così non tocca il .venv di faster-whisper.

Uso: python _allinea.py in.json out.json
  in.json : {"wav": ..., "t0": offset (s) del wav nel tempo sorgente, "cfg": {...}, "segmenti": [{"start","end","words":[{"word","start","end"}]}]}
  out.json: {"parole": [{w, s, e, s_whisper, e_whisper, conf, ok_allineamento, fallback, segmento, margine}]}  (tempi sorgente)
Come WhisperX: ogni segmento di whisper viene allineato nella sua finestra audio (±margine); se la confidenza è
bassa (tempi di whisper sbagliati) la finestra si allarga e si tiene il tentativo migliore.
"""
import json
import re
import sys

# Nel Python di sistema pandas/sklearn (numpy 2) e torchvision (torch 2.5) sono incompatibili e transformers li importerebbe: non servono.
for _m in ("sklearn", "pandas", "torchvision"):
    sys.modules[_m] = None
import unicodedata
from pathlib import Path

import numpy as np
import soundfile as sf
import torch
import torchaudio.functional as AF
from num2words import num2words
from huggingface_hub import snapshot_download
from transformers import Wav2Vec2ForCTC

STRIDE = 0.02  # secondi per frame di wav2vec2


def a_lettere(m):
    t = m.group(0)
    try:
        if re.fullmatch(r"\d+[.,]\d+", t):
            i, d = re.split(r"[.,]", t)
            return f" {num2words(int(i), lang='it')} virgola {num2words(int(d), lang='it')} "
        return f" {num2words(int(t), lang='it')} "
    except Exception:
        return " "


def normalizza(w: str, vocab: dict) -> list:
    """Parola scritta → lista di parole normalizzate (solo caratteri del vocabolario del modello)."""
    t = w.lower().replace("%", " per cento ").replace("€", " euro ").replace("&", " e ")
    t = re.sub(r"\d+(?:[.,]\d+)?", a_lettere, t)
    t = t.replace("’", "'").replace("`", "'")
    out = []
    for p in re.split(r"[\s\-–—_/]+", t):
        s = []
        for c in p:
            if c in vocab and c not in "|-":
                s.append(c)
            else:
                d = unicodedata.normalize("NFD", c)[0]
                if d in vocab and d not in "|-" and c.isalpha():
                    s.append(d)
        if s:
            out.append("".join(s))
    return out


def allinea_finestra(model, dev, x, sr, t_a, t_b, parole_norm, vocab):
    """Allinea `parole_norm` (lista di liste di sottoparole) sull'audio [t_a, t_b]. → (spans per parola, punteggio)"""
    seg = x[int(t_a * sr):int(t_b * sr)]
    if len(seg) < sr * 0.1:
        return None, 0.0
    seg = (seg - seg.mean()) / (seg.std() + 1e-7)
    with torch.inference_mode():
        em = model(torch.from_numpy(seg)[None].to(dev)).logits
        em = torch.log_softmax(em.float(), dim=-1).cpu()
    sep = vocab["|"]
    tok, owner = [], []
    for wi, subs in enumerate(parole_norm):
        for si, sw in enumerate(subs):
            if tok:
                tok.append(sep); owner.append(-1)
            for c in sw:
                tok.append(vocab[c]); owner.append(wi)
    if not tok or em.shape[1] < len(tok) + 2:
        return None, 0.0
    try:
        al, sc = AF.forced_align(em, torch.tensor([tok], dtype=torch.int32), blank=0)
    except Exception:
        return None, 0.0
    al, sc = al[0], sc[0].exp()
    # frame → token (ordine dei token = ordine dei frame non-blank con cambio)
    spans, ti, prev = [], -1, 0
    first_f = {}
    for f in range(len(al)):
        a = int(al[f])
        if a != 0 and (a != prev or prev == 0):
            ti += 1
            first_f[ti] = f
            spans.append([f, f, float(sc[f])])
        elif a != 0 and a == prev:
            spans[-1][1] = f
            spans[-1][2] = max(spans[-1][2], float(sc[f]))
        prev = a
    if len(spans) != len(tok):
        # ripetizioni di lettere uguali consecutive possono unire token: ripiego prudente
        return None, 0.0
    # un token CTC non assorbe i frame vicini: si tiene solo la parte iniziale con probabilità decente.
    # (Senza questo, durante una voce non trascritta l'ultimo carattere di una parola si allunga per secondi.)
    for sp in spans:
        f1 = sp[0]
        while f1 + 1 <= sp[1] and float(sc[f1 + 1]) >= 0.15:
            f1 += 1
        sp[1] = f1
    per = {}
    for k, o in enumerate(owner):
        if o >= 0:
            per.setdefault(o, []).append(spans[k])
    res = {}
    for o, sp in per.items():
        s = t_a + sp[0][0] * STRIDE
        e = t_a + (sp[-1][1] + 1) * STRIDE
        res[o] = (s, e, float(np.mean([p[2] for p in sp])))
    tot = float(np.mean([v[2] for v in res.values()])) if res else 0.0
    return res, tot


def main():
    inp = json.load(open(sys.argv[1], encoding="utf-8"))
    cfg = inp["cfg"]["allineamento"]
    t0 = inp.get("t0", 0.0)
    x, sr = sf.read(inp["wav"], dtype="float32")
    if x.ndim > 1:
        x = x.mean(axis=1)
    dur = len(x) / sr
    dev = "cuda" if torch.cuda.is_available() else "cpu"
    path = snapshot_download(cfg["modello"], allow_patterns=["*.json", "*.bin", "*.txt"])
    vocab = json.load(open(Path(path) / "vocab.json", encoding="utf-8"))
    st = Path(path) / "model.safetensors"
    if not st.exists():  # il repo ha solo pytorch_model.bin e transformers rifiuta torch.load con torch < 2.6: convertiamo una volta
        from safetensors.torch import save_file
        sd = torch.load(Path(path) / "pytorch_model.bin", map_location="cpu", weights_only=True)
        save_file({k: v.contiguous() for k, v in sd.items()}, str(st), metadata={"format": "pt"})
    model = Wav2Vec2ForCTC.from_pretrained(path, use_safetensors=True).to(dev).eval()
    margini = [cfg["margine_s"]] + list(cfg["margini_riprova_s"])
    out = []
    for si, sg in enumerate(inp["segmenti"]):
        words = sg["words"]
        if not words:
            continue
        norm = [normalizza(w["word"], vocab) for w in words]
        idx = [i for i, n in enumerate(norm) if n]
        pn = [norm[i] for i in idx]
        best = None
        for m in margini:
            a = max(0.0, sg["start"] - t0 - m)
            if out and not sg.get("recupero"):
                # allineamento monotono: la finestra non torna indietro sulla parola già allineata del segmento prima
                a = max(a, min(out[-1]["e"] - t0 - 0.02, sg["end"] - t0 - 0.2))
            b = min(dur, sg["end"] - t0 + m)
            res, tot = allinea_finestra(model, dev, x, sr, a, b, pn, vocab) if pn else (None, 0.0)
            if res is not None and (best is None or tot > best[1]):
                best = (res, tot, m)
            if best and best[1] >= cfg["conf_minima_segmento"]:
                break
        res = best[0] if best else {}
        marg = best[2] if best else None
        for k, w in enumerate(words):
            sw, ew = w["start"], w["end"]
            r = res.get(idx.index(k)) if k in idx else None
            fb, ok = False, True
            if r is None:
                s, e, conf, fb, ok = sw, ew, 0.0, True, False
            else:
                s, e, conf = r[0] + t0, r[1] + t0, r[2]
                ok = conf >= cfg["conf_minima_parola"]
                if not ok and abs(s - sw) > 0.6:  # ultima risorsa: tempi di whisper, con flag
                    s, e, fb = sw, ew, True
            out.append({"w": w["word"].strip(), "s": round(s, 3), "e": round(e, 3), "s_whisper": round(sw, 3),
                        "e_whisper": round(ew, 3), "conf": round(conf, 3), "ok_allineamento": bool(ok and not fb),
                        "fallback": fb, "segmento": si, "margine": marg})
    json.dump({"parole": out}, open(sys.argv[2], "w", encoding="utf-8"), ensure_ascii=False)


if __name__ == "__main__":
    main()
