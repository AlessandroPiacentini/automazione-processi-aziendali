"""Stadio 1 — Ascolto preciso.

Uso:  python engine/v3/ascolto.py 2_in_lavorazione/PROGETTO [--profilo verticali|lezioni] [--da S --a S] [--sorgente FILE]
Uscita: PROGETTO/ascolto.json (+ ascolto_16k.wav)

1. audio mono 16 kHz dalla sorgente (audio della camera);
2. faster-whisper large-v3 (cuda), word_timestamps, prompt disfluente, SENZA vad_filter né condizionamento;
3. allineamento forzato CTC per segmento (sottoprocesso col Python di sistema, vedi _allinea.py);
4. profilo d'energia a 10 ms, rumore di fondo, VAD Silero (solo analisi), pitch;
5. classificazione dei tratti non-parola: silenzio | respiro | rumore | voce_non_trascritta.
Tutti i tempi sono in secondi della SORGENTE (anche se si ascolta solo una finestra --da/--a).
"""
import argparse
import gc
import json
import os
import subprocess
import sys
import tempfile
import time
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).parent))
sys.path.insert(0, str(Path(__file__).parents[1]))
import comune as C

PASSO = 0.01


def _pezzi(x, sr, max_s=28.0, cerca=(20.0, 28.0)):
    """Confini dei pezzi (campioni): ogni ~20–28 s, sul punto più silenzioso. large-v3 su file lunghi in un colpo solo
    degenera (parole inventate o saltate, tempi sovrapposti); a pezzi no."""
    db = C.profilo_db(x, sr, 0.01, 0.025)
    tagli, a = [0], 0.0
    while len(x) / sr - a > max_s:
        f0, f1 = int((a + cerca[0]) * 100), int((a + cerca[1]) * 100)
        k = f0 + int(np.argmin(db[f0:f1]))
        tagli.append(int(k * 0.01 * sr))
        a = k * 0.01
    tagli.append(len(x))
    return tagli


def trascrivi(wav, t0, cfg, pezzi=False):
    """faster-whisper large-v3 → segmenti con parole (tempi sorgente)."""
    try:
        from cuda_setup import setup_cuda_dlls
        setup_cuda_dlls()
    except Exception:
        pass
    from faster_whisper import WhisperModel
    wc = cfg["whisper"]
    x, _ = C.leggi_wav(wav)
    model = WhisperModel(wc["modello"], device="cuda", compute_type=wc["compute_type"])
    sr = cfg["sr"]
    tagli = _pezzi(x, sr) if pezzi else [0, len(x)]
    out = []
    for c0, c1 in zip(tagli[:-1], tagli[1:]):
        off = t0 + c0 / sr
        segs, info = model.transcribe(
            x[c0:c1], language=wc["lingua"], word_timestamps=True, vad_filter=wc["vad_filter"],
            condition_on_previous_text=wc["condition_on_previous_text"], initial_prompt=wc["prompt"],
            beam_size=wc["beam_size"])
        for s in segs:
            out.append({"start": s.start + off, "end": s.end + off, "text": s.text.strip(),
                        "words": [{"word": w.word, "start": w.start + off, "end": w.end + off, "prob": w.probability}
                                  for w in (s.words or [])]})
    del model
    gc.collect()  # libera la GPU prima dell'allineamento
    return out


def recupera_voce(wav, t0, tratti, cfg):
    """Secondo passaggio: i tratti di voce lunghi che whisper ha saltato vengono ritrascritti da soli (con un po' di
    contesto) e restituiti come segmenti da allineare. Whisper salta spesso intere frasi nei file lunghi."""
    lunghi = [t for t in tratti if t["tipo"] == "voce_non_trascritta" and t["e"] - t["s"] >= cfg["tratti"]["recupero_min_s"]]
    if not lunghi:
        return []
    try:
        from cuda_setup import setup_cuda_dlls
        setup_cuda_dlls()
    except Exception:
        pass
    from faster_whisper import WhisperModel
    wc = cfg["whisper"]
    x, sr = C.leggi_wav(wav)
    model = WhisperModel(wc["modello"], device="cuda", compute_type=wc["compute_type"])
    nuovi = []
    for tr in lunghi:
        a, b = max(t0, tr["s"] - 0.6), min(t0 + len(x) / sr, tr["e"] + 0.6)
        seg = x[int((a - t0) * sr):int((b - t0) * sr)]
        segs, _ = model.transcribe(seg, language=wc["lingua"], word_timestamps=True, vad_filter=False,
                                   condition_on_previous_text=False,
                                   initial_prompt=None if wc.get("recupero_senza_prompt") else wc["prompt"],
                                   beam_size=wc["beam_size"])
        for s in segs:
            ws = [{"word": w.word, "start": w.start + a, "end": w.end + a, "prob": w.probability} for w in (s.words or [])
                  if tr["s"] - 0.3 <= (w.start + w.end) / 2 + a <= tr["e"] + 0.3]
            if ws:
                nuovi.append({"start": ws[0]["start"], "end": ws[-1]["end"], "text": s.text.strip(), "words": ws, "recupero": True})
    del model
    gc.collect()
    return nuovi


def _n(w):
    return "".join(c for c in w.lower() if c.isalpha())


def verifica_vietate(wav, t0, parole, cfg):
    """Il prompt disfluente ("taglia questa parte. Blocco 2…") fa sentire a whisper "taglia"/"Blocco" dove c'è altro,
    soprattutto all'inizio di una ripresa. Per ogni parola vietata si riascolta la finestra SENZA prompt: se non è
    confermata, la parola non è mai stata detta. → indici delle parole da togliere (la loro voce diventa
    `voce_non_trascritta` e verrà ritrascritta dal recupero)."""
    vietate = set(cfg["qc"]["vietate"]) - {"idea"}
    cand = [k for k, w in enumerate(parole) if _n(w["w"]) in vietate]
    if not cand:
        return set()
    try:
        from cuda_setup import setup_cuda_dlls
        setup_cuda_dlls()
    except Exception:
        pass
    from faster_whisper import WhisperModel
    wc = cfg["whisper"]
    x, sr = C.leggi_wav(wav)
    model = WhisperModel(wc["modello"], device="cuda", compute_type=wc["compute_type"])
    non_confermate = set()
    for k in cand:
        w = parole[k]
        a, b = max(t0, w["s"] - 1.5), min(t0 + len(x) / sr, w["e"] + 1.5)
        segs, _ = model.transcribe(x[int((a - t0) * sr):int((b - t0) * sr)], language=wc["lingua"], word_timestamps=True,
                                   vad_filter=False, condition_on_previous_text=False, initial_prompt=None, beam_size=wc["beam_size"])
        ok = any(_n(q.word) in vietate and w["s"] - 0.4 <= (q.start + q.end) / 2 + a <= w["e"] + 0.4
                 for s_ in segs for q in (s_.words or []))
        if not ok:
            non_confermate.add(k)
    del model
    gc.collect()
    return non_confermate


def risolvi_sovrapposizioni(parole):
    """Due parole con tempi sovrapposti per più della metà della più corta sono lo stesso suono contato due volte
    (prima passata + recupero): si tiene quella con confidenza maggiore."""
    parole = sorted(parole, key=lambda w: (w["s"], w["e"]))
    out = []
    for w in parole:
        if out:
            q = out[-1]
            sov = min(w["e"], q["e"]) - max(w["s"], q["s"])
            if sov > 0.5 * min(w["e"] - w["s"], q["e"] - q["s"]) and sov > 0.04:
                if w["conf"] > q["conf"]:
                    out[-1] = w
                continue
        out.append(w)
    return out


def allinea(wav, t0, segmenti, cfg):
    """Allineamento forzato in un sottoprocesso (Python di sistema: config.json o variabile ALLINEAMENTO_PYTHON)."""
    python = os.environ.get("ALLINEAMENTO_PYTHON") or cfg["allineamento"]["python"]
    with tempfile.TemporaryDirectory() as td:
        fin, fout = Path(td, "in.json"), Path(td, "out.json")
        fin.write_text(json.dumps({"wav": str(wav), "t0": t0, "cfg": cfg, "segmenti": segmenti}), encoding="utf-8")
        script = Path(__file__).with_name("_allinea.py")
        r = subprocess.run([python, str(script), str(fin), str(fout)],
                           capture_output=True, text=True, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        if r.returncode != 0:
            raise RuntimeError("allineamento fallito:\n" + r.stderr[-2000:])
        return json.loads(fout.read_text(encoding="utf-8"))["parole"]


def vad_silero(x, sr, soglia=0.35):
    """Tratti di voce secondo Silero (incluso in faster-whisper). Soglia bassa: serve a non perdere voce debole."""
    from faster_whisper.vad import VadOptions, get_speech_timestamps
    opt = VadOptions(threshold=soglia, min_speech_duration_ms=60, min_silence_duration_ms=80, speech_pad_ms=0)
    return [(t["start"] / sr, t["end"] / sr) for t in get_speech_timestamps(x, opt, sampling_rate=sr)]


def classifica_tratti(parole, db, voiced, floor, vad, t0, cfg):
    """Tratti attivi (sopra il rumore) che non appartengono a nessuna parola → tipo."""
    tc = cfg["tratti"]
    n = len(db)
    soglia = floor + tc["voce_sopra_rumore_db"]
    mask = np.zeros(n, dtype=bool)  # frame "di parola"
    for k, w in enumerate(parole):
        a = max(0, int((w["s"] - t0 - tc["testa_parola_s"]) / PASSO))
        b = min(n, int((w["e"] - t0) / PASSO) + 1)
        mask[a:b] = True
        lim = min(n, b + int(tc["coda_parola_max_s"] / PASSO))
        if k + 1 < len(parole):
            lim = min(lim, int((parole[k + 1]["s"] - t0) / PASSO))
        f = b  # la coda della parola (sillaba finale che scende piano) appartiene alla parola
        while f < lim and db[f] > soglia:
            mask[f] = True
            f += 1
    attivo = (db > soglia) & ~mask
    vadm = np.zeros(n, dtype=bool)
    for a, b in vad:
        vadm[max(0, int(a / PASSO)):int(b / PASSO) + 1] = True
    tratti, f = [], 0
    while f < n:
        if not attivo[f]:
            f += 1
            continue
        g = f
        while g < n and (attivo[g] or (g + 3 < n and attivo[g:g + 4].any())):  # unisce buchi < 40 ms
            g += 1
        d = (g - f) * PASSO
        if d >= 0.05:
            vf = float(voiced[f:g].mean())
            vq = float(vadm[f:g].mean())
            if d >= tc["voce_non_trascritta_min_s"] and (vf >= tc["voiced_quota_voce"] or (vf >= 0.15 and vq >= 0.7 and d >= 0.2)):
                tipo = "voce_non_trascritta"
            elif vf < tc["voiced_quota_voce"] and tc["respiro_min_s"] <= d <= tc["respiro_max_s"]:
                tipo = "respiro"
            else:
                tipo = "rumore"
            tratti.append({"s": round(t0 + f * PASSO, 3), "e": round(t0 + g * PASSO, 3), "tipo": tipo,
                           "voiced": round(vf, 2), "vad": round(vq, 2), "db_max": round(float(db[f:g].max()), 1)})
        f = g
    return C.rivaluta_tratti(tratti, parole, floor)


def ascolta(sorgente, out_dir, profilo="verticali", t0=None, t1=None, wav_nome="ascolto_16k.wav", pezzi=False) -> dict:
    cfg = C.carica_config(profilo)
    out_dir = Path(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    wav = C.estrai_audio(sorgente, out_dir / wav_nome, t0, t1, cfg["sr"])
    off = t0 or 0.0
    x, sr = C.leggi_wav(wav)
    tempi = {}
    t = time.time()
    # a pezzi (silenzi) se richiesto o se la config lo prevede: su un file lungo in un colpo whisper sbaglia le riprese
    segs = trascrivi(wav, off, cfg, pezzi or bool(cfg["whisper"].get("pezzi")))
    tempi["whisper_s"] = round(time.time() - t, 1)
    t = time.time()
    parole = allinea(wav, off, segs, cfg)
    tempi["allineamento_s"] = round(time.time() - t, 1)
    parole.sort(key=lambda w: (w["s"], w["e"]))
    db = C.profilo_db(x, sr, PASSO, cfg["finestra_rms_s"])
    voiced = C.voiced_frames(x, sr, PASSO, cfg["tratti"]["voiced_autocorr"])
    floor = C.rumore_db(db, cfg["rumore_percentile"], PASSO)
    vad_loc = vad_silero(x, sr)
    vad = [(a + off, b + off) for a, b in vad_loc]
    tratti = classifica_tratti(parole, db, voiced, floor, vad_loc, off, cfg)
    rimosse = []
    if cfg["whisper"].get("verifica_vietate"):
        t = time.time()
        togli = verifica_vietate(wav, off, parole, cfg)
        if togli:
            rimosse = [parole[k]["w"] + f"@{parole[k]['s']:.2f}" for k in sorted(togli)]
            parole = [w for k, w in enumerate(parole) if k not in togli]
            tratti = classifica_tratti(parole, db, voiced, floor, vad_loc, off, cfg)
        tempi["verifica_vietate_s"] = round(time.time() - t, 1)
    # recupero delle frasi saltate da whisper
    t = time.time()
    nuovi = recupera_voce(wav, off, tratti, cfg)
    if nuovi:
        extra = allinea(wav, off, nuovi, cfg)
        for w in extra:  # niente doppioni con parole già presenti
            sov = sum(max(0.0, min(w["e"], q["e"]) - max(w["s"], q["s"])) for q in parole)
            if sov < 0.5 * (w["e"] - w["s"]):
                w["recuperata"] = True
                parole.append(w)
        parole = risolvi_sovrapposizioni(parole) if cfg["whisper"].get("verifica_vietate") else sorted(parole, key=lambda w: (w["s"], w["e"]))
        tratti = classifica_tratti(parole, db, voiced, floor, vad_loc, off, cfg)
    tempi["recupero_s"] = round(time.time() - t, 1)
    for i, w in enumerate(parole):
        w["i"] = i
    # parole la cui posizione non cade nella voce rilevata dal VAD (allucinazioni o allineamento sbagliato)
    for w in parole:
        sov = sum(max(0.0, min(w["e"], b) - max(w["s"], a)) for a, b in vad)
        w["fuori_vad"] = bool(sov < 0.3 * max(w["e"] - w["s"], 1e-3))
    return {"sorgente": str(sorgente), "t0": off, "durata": len(x) / sr, "wav": str(wav), "profilo": profilo,
            "passo": PASSO, "rumore_db": round(floor, 1), "parole": parole, "tratti": tratti,
            "vad": [[round(a, 3), round(b, 3)] for a, b in vad],
            "db": [round(float(v), 1) for v in db], "voiced": "".join(map(str, voiced.tolist())),
            "testo": " ".join(s["text"] for s in segs), "tempi": tempi, "vietate_rimosse": rimosse,
            "segmenti_whisper": [{"start": s["start"], "end": s["end"], "text": s["text"]} for s in segs]}


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("progetto")
    ap.add_argument("--profilo", default=None, choices=["verticali", "lezioni"])
    ap.add_argument("--da", type=float)
    ap.add_argument("--a", type=float)
    ap.add_argument("--sorgente")
    a = ap.parse_args()
    prj = C.percorso_progetto(a.progetto)
    src = a.sorgente or C.carica_json(prj / "progetto.json")["sorgente"]
    profilo = a.profilo or ("lezioni" if prj.name.upper().startswith("L") else "verticali")
    res = ascolta(src, prj, profilo, a.da, a.a)
    C.salva_json(res, prj / "ascolto.json")
    print(f"ascolto.json: {len(res['parole'])} parole, {len(res['tratti'])} tratti, rumore {res['rumore_db']} dB, {res['tempi']}")


if __name__ == "__main__":
    main()
