"""Stadio 6 — Cancello di qualità sul file FINALE renderizzato.

Uso:  python engine/v3/qc.py 2_in_lavorazione/PROGETTO VIDEO_FINALE.mp4 [--offset S | --piano montaggio.json] [--profilo verticali|lezioni]
Serve PROGETTO/bordi.json (prodotto da bordi.py) e PROGETTO/ascolto.json.
Uscita: PROGETTO/qc_report.json + qc_report.html (+ qc_v3/ con estratti audio e fotogrammi). Exit code 1 se un controllo bloccante fallisce:
in quel caso il video NON va in 3_da_rivedere.

Controlli (tutti sul file finale):
 1. ritrascrizione large-v3 (con allineamento) e confronto col testo atteso: parola mancante / in più / troncata ai tagli
 2. energia 30 ms prima e dopo ogni taglio ≤ rumore + 10 dB (i tagli `coarticolazione` sono elencati a parte)
 3. nessun silenzio > limite, nessun respiro rimasto (esclusi intro/outro)
 4. parole vietate assenti
 5. loudness, true peak, durata audio = durata video (±1 frame)
 6. HTML con audio ±2 s per ogni taglio e fotogrammi dei tagli più grandi
Tagli vicini (< 100 ms) a una parola con bassa confidenza di allineamento → lista "da_verificare".
"""
import argparse
import difflib
import html
import json
import re
import subprocess
import sys
import tempfile
from pathlib import Path

import numpy as np
import soundfile as sf

sys.path.insert(0, str(Path(__file__).parent))
import comune as C

try:
    from num2words import num2words
except Exception:  # num2words non disponibile: i numeri restano cifre
    num2words = None

NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)


# ------------------------------------------------------------------ utilità testo

def norm(s: str) -> str:
    """Parola normalizzata per i confronti: minuscolo, numeri in lettere, solo lettere."""
    s = s.lower().replace("’", "'")
    if num2words:
        s = re.sub(r"\d+", lambda m: num2words(int(m.group(0)), lang="it"), s)
    return re.sub(r"[^a-zàèéìíòóùú]", "", s)


def ritrascrivi(x: np.ndarray, sr: int = 16000, profilo: str = "verticali", senza_prompt: bool = False) -> list:
    """Ritrascrizione large-v3 di un array audio mono 16 kHz → [{word, start, end, prob}]. Libera la GPU alla fine."""
    import ascolto as ASC
    cfg = C.carica_config(profilo)
    if senza_prompt:  # il prompt disfluente ("Blocco 2…") spinge whisper a sentire "Blocco" dove c'è altro
        cfg["whisper"]["prompt"] = None
    with tempfile.TemporaryDirectory() as td:
        wav = Path(td) / "x.wav"
        sf.write(str(wav), x, sr)
        segs = ASC.trascrivi(wav, 0.0, cfg)
    return [w for s in segs for w in s["words"]]


# ------------------------------------------------------------------ misure sul file finale

def _run(cmd, **kw):
    return subprocess.run(cmd, capture_output=True, text=True, creationflags=NO_WINDOW, **kw)


def loudness(video) -> dict:
    r = _run([C.ffmpeg_bin(), "-nostats", "-i", str(video), "-vn", "-af", "ebur128=peak=true", "-f", "null", "-"])
    txt = r.stderr[r.stderr.rfind("Summary:"):]
    i = re.search(r"I:\s+(-?[\d.]+) LUFS", txt)
    p = re.search(r"Peak:\s+(-?[\d.]+) dBFS", txt)
    return {"lufs": float(i.group(1)) if i else None, "true_peak": float(p.group(1)) if p else None}


def durate(video) -> dict:
    r = _run(["ffprobe", "-v", "error", "-show_entries", "stream=codec_type,duration,r_frame_rate", "-of", "json", str(video)])
    d = {"fps": 30.0}
    for s in json.loads(r.stdout)["streams"]:
        if s["codec_type"] == "video":
            n, m = s["r_frame_rate"].split("/")
            d["fps"] = float(n) / float(m)
            d["video"] = float(s.get("duration", 0))
        elif s["codec_type"] == "audio":
            d["audio"] = float(s.get("duration", 0))
    return d


def confronta(attese: list, sentiti: list):
    """Confronto a caratteri tra testo atteso e ritrascritto. attese/sentiti = [(parola_normalizzata, indice)].
    Ritorna blocchi di differenza con le parole coinvolte."""
    def stringa(lst):
        s, idx = "", []
        for k, (w, _) in enumerate(lst):
            s += w
            idx += [k] * len(w)
        return s, idx
    sa, ia = stringa(attese)
    ss, is_ = stringa(sentiti)
    sm = difflib.SequenceMatcher(None, sa, ss, autojunk=False)
    out = []
    for tag, a0, a1, b0, b1 in sm.get_opcodes():
        if tag == "equal":
            continue
        out.append({"tipo": {"delete": "mancante", "insert": "in_piu", "replace": "diversa"}[tag],
                    "attese": sorted(set(ia[a0:a1])) if a1 > a0 else ([ia[min(a0, len(ia) - 1)]] if ia else []),
                    "sentite": sorted(set(is_[b0:b1])) if b1 > b0 else [], "lunghezza": max(a1 - a0, b1 - b0),
                    "testo_atteso": sa[a0:a1], "testo_sentito": ss[b0:b1]})
    return out


def latenza_audio(src_wav, segmenti, fin_wav, max_s=150.0, offset=0.0) -> float:
    """Ritardo (s) dell'audio renderizzato rispetto alla concatenazione dei segmenti: i filtri di render_audio
    (denoise, compressore, loudnorm) ritardano il segnale di qualche decina di ms. Correlazione degli inviluppi a 5 ms."""
    x, sr = C.leggi_wav(src_wav)
    y, _ = C.leggi_wav(fin_wav)
    exp = np.concatenate([x[int(s["in"] * sr):int(s["out"] * sr)] for s in segmenti])
    y = y[int(offset * sr):]  # il finale può cominciare con l'intro
    n = int(min(len(exp), len(y), max_s * sr))
    a = np.clip(C.profilo_db(exp[:n], sr, 0.005, 0.02), -70, 0)
    b = np.clip(C.profilo_db(y[:n], sr, 0.005, 0.02), -70, 0)
    a, b = a - a.mean(), b - b.mean()
    k = max(range(-40, 41), key=lambda k: float(np.dot(a[max(0, -k):len(a) - max(0, k)], b[max(0, k):len(b) - max(0, -k)])) / (len(a) - abs(k)))
    return k * 0.005


def lag_locale(exp, y, sr, t_exp, globale, mezza=0.5, raggio=0.08):
    """Posizione (s) nel finale di un punto del montato atteso: correlazione sulla forma d'onda in ±`mezza` s attorno al
    punto, ±`raggio` s di ritardo. Se la correlazione è debole, vale il ritardo globale."""
    from scipy.signal import correlate
    i0, i1 = int(max(0, t_exp - mezza) * sr), int((t_exp + mezza) * sr)
    e = exp[i0:i1].astype(np.float64)
    L = int(raggio * sr)
    j0 = max(0, i0 + int(globale * sr) - L)
    w = y[j0:i1 + int(globale * sr) + L].astype(np.float64)
    if len(e) < sr // 10 or len(w) < len(e) or np.std(e) < 1e-5:
        return globale
    c = correlate(w, e, mode="valid", method="fft")
    en = np.sqrt(np.convolve(w ** 2, np.ones(len(e)), mode="valid") + 1e-9) * np.sqrt(np.sum(e ** 2) + 1e-9)
    nc = c / en
    k = int(np.argmax(nc))
    if nc[k] < 0.3:
        return globale
    return (j0 + k - i0) / sr


# ------------------------------------------------------------------ controlli

def esegui(prj, video, offset=0.0, profilo=None, html_estratti=True) -> dict:
    import ascolto as ASC
    prj = C.percorso_progetto(prj)
    video = Path(video)
    bordi = C.carica_json(prj / "bordi.json")
    src = C.carica_json(prj / "ascolto.json")
    profilo = profilo or bordi.get("profilo", "verticali")
    cfg = C.carica_config(profilo)
    qcc = cfg["qc"]
    out_dir = prj / "qc_v3"
    out_dir.mkdir(exist_ok=True)

    fin = ASC.ascolta(video, out_dir, profilo, wav_nome="finale_16k.wav", pezzi=True)  # ritrascrizione + allineamento + tratti del FINALE
    C.salva_json({k: v for k, v in fin.items() if k not in ("db", "voiced")}, out_dir / "ascolto_finale.json")
    db = np.asarray(fin["db"], dtype=np.float32)
    dur_m = bordi["durata_montato"]
    # Rumore di fondo del FINALE: nel parlato fitto il percentile basso del finale è solo il fondo delle parole (−50 dB), non
    # il fondo vero. Lo stimo dal rumore della sorgente + il guadagno applicato (p90 finale − p90 sorgente nei tratti tenuti).
    sdb = np.asarray(src["db"], dtype=np.float32)
    tenuto = np.concatenate([sdb[int((s["in"] - src["t0"]) / 0.01):int((s["out"] - src["t0"]) / 0.01)] for s in bordi["segmenti"]])
    guadagno = float(np.percentile(db, 90) - np.percentile(tenuto, 90))
    floor = min(float(src["rumore_db"] + guadagno), fin["rumore_db"])
    voiced_fin = np.array(list(fin["voiced"]), dtype=np.uint8)
    fin["tratti"] = ASC.classifica_tratti(fin["parole"], db, voiced_fin, floor, [(a - fin["t0"], b - fin["t0"]) for a, b in fin["vad"]], fin["t0"], cfg)
    x_fin, sr_fin = C.leggi_wav(fin["wav"])
    lat = latenza_audio(src["wav"], bordi["segmenti"], fin["wav"], offset=offset)

    def rms_db(a, b):  # livello RMS (dB) del segnale finale in [a, b] secondi
        seg = x_fin[max(0, int(a * sr_fin)):max(1, int(b * sr_fin))]
        return float(10 * np.log10(np.mean(seg.astype(np.float64) ** 2) + 1e-10)) if len(seg) else -100.0
    bloccanti, avvisi = [], []

    # 1. testo atteso vs ritrascritto ------------------------------------------------------
    exp_wav, sr_e = C.leggi_wav(src["wav"])
    exp = np.concatenate([exp_wav[int(sg["in"] * sr_e):int(sg["out"] * sr_e)] for sg in bordi["segmenti"]])
    # posizione di ogni taglio nel finale: correlazione sulla forma d'onda attorno al taglio (offset dell'intro compreso)
    tagli = [dict(t, t_video=t["t_montato"] + lag_locale(exp, x_fin, sr_fin, t["t_montato"], offset + lat)) for t in bordi["tagli"]]
    seg_src = bordi["segmenti"]
    att_par = {w["i"]: w for w in src["parole"]}
    # il testo atteso è quello di whisper sulla sorgente: le parole che il VAD non vede nella voce (allucinazioni) e le
    # vietate non si pretendono nel finale
    att = [(norm(w["w"]), w["i"]) for w in bordi["attese"] if norm(w["w"]) and norm(w["w"]) not in set(qcc["vietate"])]
    # parole opzionali: il VAD non le vede nella voce e la confidenza è bassa (possibili allucinazioni): se mancano non è un errore
    opz = {i for _, i in att if att_par[i].get("fuori_vad") and att_par[i]["conf"] < 0.5}
    bordo_parole = set()  # parole attese che aprono o chiudono un segmento
    for a, b in bordi["intervalli"]:
        bordo_parole |= {a, b}
    sent_w = [w for w in fin["parole"] if offset - 0.3 <= w["s"] <= offset + dur_m + 0.3 and norm(w["w"])]
    # parole vietate sentite: con il prompt disfluente whisper sente "Blocco" dove c'è altro. Si riascolta la finestra
    # senza prompt: se non è più vietata, si sostituisce con quello che sente lì (e si annota).
    vietate_set = set(qcc["vietate"]) - {"idea"}
    for k in range(len(sent_w)):
        w = sent_w[k]
        if norm(w["w"]) in vietate_set:
            a_, b_ = max(0.0, w["s"] - 2.0), w["e"] + 2.0
            ws = ritrascrivi(x_fin[int(a_ * sr_fin):int(b_ * sr_fin)], sr_fin, profilo, senza_prompt=True)
            nuovi = [{"w": q["word"].strip(), "s": q["start"] + a_, "e": q["end"] + a_} for q in ws
                     if w["s"] - 0.1 <= (q["start"] + q["end"]) / 2 + a_ <= w["e"] + 0.1]
            if not any(norm(q["w"]) in vietate_set for q in nuovi):
                avvisi.append({"controllo": "vietate", "problema": "allucinazione_da_prompt", "parola": w["w"], "t_video": round(w["s"], 2),
                               "senza_prompt": " ".join(q["w"] for q in nuovi)})
                sent_w[k] = nuovi[0] if nuovi else {"w": "", "s": w["s"], "e": w["e"]}
                for extra in nuovi[1:]:
                    sent_w.append(extra)
    sent_w = sorted([w for w in sent_w if norm(w["w"])], key=lambda w: w["s"])
    sent = [(norm(w["w"]), k) for k, w in enumerate(sent_w)]

    def t_montato(t_src):  # secondi sorgente → secondi del montato
        acc = 0.0
        for s in seg_src:
            if s["in"] - 1e-3 <= t_src <= s["out"] + 1e-3:
                return acc + t_src - s["in"]
            acc += s["out"] - s["in"]
        return None

    def vicino_taglio(tm, tol=0.3):
        return tm is not None and any(abs(tm - t["t_montato"]) <= tol for t in tagli)

    # voce non trascritta lasciata nei segmenti (avviso del motore): le parole sentite lì dentro non sono "in più"
    vnt_m = []
    for av in bordi["avvisi"]:
        a_, b_ = t_montato(av["t"]), t_montato(av["e"])
        if a_ is not None and b_ is not None:
            vnt_m.append((a_ - 0.3, b_ + 0.3))
    for d in confronta(att, sent):
        ia = [att[k][1] for k in d["attese"]]
        tm = t_montato(att_par[ia[0]]["s"]) if ia else None
        if tm is None and d["sentite"]:
            tm = sent_w[d["sentite"][0]]["s"] - offset
        vic = vicino_taglio(tm) or any(i in bordo_parole for i in ia)
        rec = {**d, "parole_attese": [att_par[i]["w"] for i in ia], "t_montato": None if tm is None else round(tm, 2),
               "parole_sentite": [sent_w[k]["w"] for k in d["sentite"]], "vicino_a_taglio": bool(vic), "indici_attese": ia}
        lung_att = [len(att[k][0]) for k in d["attese"]]
        lung_sent = [len(sent[k][0]) for k in d["sentite"]]
        intera_att = bool(lung_att) and d["lunghezza"] >= sum(lung_att) and max(lung_att) >= 4
        intera_sent = bool(lung_sent) and d["lunghezza"] >= sum(lung_sent) and max(lung_sent) >= 4
        dentro_vnt = d["tipo"] == "in_piu" and tm is not None and any(a_ <= tm <= b_ for a_, b_ in vnt_m)
        ripetizione = d["tipo"] == "mancante" and any(att[k][0] == att[k + 1][0] for k in d["attese"] if k + 1 < len(att))             or d["tipo"] == "mancante" and any(att[k][0] == att[k - 1][0] for k in d["attese"] if k > 0)
        # parola "in più" che esiste anche subito accanto nel testo atteso: è uno spostamento del confronto, non una parola in più
        spostata = d["tipo"] == "in_piu" and bool(d["attese"]) and             any(att[j][0] == d["testo_sentito"] for k in d["attese"] for j in range(max(0, k - 3), min(len(att), k + 4)))
        coart_vicino = vic and tm is not None and any(t["flag"] == "coarticolazione" and abs(tm - t["t_montato"]) <= 0.3 for t in tagli)
        if d["tipo"] == "mancante" and d["attese"] and all(att[k][1] in opz for k in d["attese"]):
            avvisi.append({"controllo": "testo", "problema": "parola_opzionale_non_sentita", **rec})
        elif coart_vicino and not (d["tipo"] == "mancante" and intera_att):
            # nei tagli `coarticolazione` (parole senza silenzio tra loro) decide l'umano: elencato, non bloccante
            avvisi.append({"controllo": "testo", "problema": "al_taglio_coarticolazione_da_ascoltare", **rec})
        elif spostata:
            avvisi.append({"controllo": "testo", "problema": "parola_spostata_nel_confronto", **rec})
        elif dentro_vnt or ripetizione:  # voce lasciata apposta / ripetizione tolta (whisper l'aveva duplicata)
            avvisi.append({"controllo": "testo", "problema": "ripetizione_o_voce_non_trascritta_" + d["tipo"], **rec})
        elif (d["tipo"] == "mancante" and intera_att) or (d["tipo"] == "in_piu" and intera_sent):
            bloccanti.append({"controllo": "testo", "problema": d["tipo"], **rec})
        elif vic and d["lunghezza"] >= 2 and d["tipo"] in ("mancante", "diversa", "in_piu"):
            bloccanti.append({"controllo": "testo", "problema": "parola_troncata_o_diversa" if d["tipo"] != "in_piu" else "in_piu_al_taglio", **rec})
        else:
            avvisi.append({"controllo": "testo", "problema": d["tipo"], **rec})

    # difetti di testo bloccanti: si riascolta la finestra SENZA prompt (le varianti di whisper spariscono, i veri tagli no)
    bt = [b for b in bloccanti if b["controllo"] == "testo" and b.get("t_montato") is not None]
    if bt:
        sr_ = sr_fin
        pezzi, offs = [], []
        pad = np.zeros(int(1.0 * sr_), dtype=np.float32)
        acc = 0.0
        for b in bt:
            a_ = max(0.0, b["t_montato"] + offset + lat - 2.5)
            seg = x_fin[int(a_ * sr_):int((a_ + 5.0) * sr_)]
            offs.append((acc, a_, acc + len(seg) / sr_))
            pezzi += [seg, pad]
            acc += len(seg) / sr_ + 1.0
        ws = ritrascrivi(np.concatenate(pezzi), sr_, profilo, senza_prompt=True)
        # stesse finestre sulla SORGENTE (senza prompt): se le parole attese non ci sono nemmeno lì, il testo atteso
        # (prima passata di whisper, col prompt) era sbagliato
        pezzi_s, offs_s = [], []
        acc_s = 0.0
        for b in bt:
            i0_ = (b.get("indici_attese") or [None])[0]
            ts0 = att_par[i0_]["s"] if i0_ is not None else None
            if ts0 is None:
                offs_s.append(None)
                continue
            a_s = max(src["t0"], ts0 - 2.5)
            seg_ = exp_wav[int((a_s - src["t0"]) * sr_e):int((a_s - src["t0"] + 5.0) * sr_e)]
            offs_s.append((acc_s, acc_s + len(seg_) / sr_e))
            pezzi_s += [seg_, np.zeros(int(sr_e), dtype=np.float32)]
            acc_s += len(seg_) / sr_e + 1.0
        ws_s = ritrascrivi(np.concatenate(pezzi_s), sr_e, profilo, senza_prompt=True) if pezzi_s else []
        for b, o_s in zip(bt, offs_s):
            if o_s is not None and b["problema"] in ("mancante", "parola_troncata_o_diversa"):
                testo_s = "".join(norm(w["word"]) for w in ws_s if o_s[0] - 0.05 <= (w["start"] + w["end"]) / 2 <= o_s[1] + 0.05)
                attese_ = [norm(x) for x in b["parole_attese"]]
                if attese_ and not all(x and x in testo_s for x in attese_):
                    b["declassato"] = "atteso non confermato nemmeno nella sorgente (senza prompt): testo di whisper sbagliato"
        for b, (o0, a_, o1) in zip(bt, offs):
            testo = "".join(norm(w["word"]) for w in ws if o0 - 0.05 <= (w["start"] + w["end"]) / 2 <= o1 + 0.05)
            if b["problema"] in ("mancante", "parola_troncata_o_diversa"):
                attese_ = [norm(x) for x in b["parole_attese"]]
                ok = all(x and x in testo for x in attese_)
            else:  # in_piu / in_piu_al_taglio
                ok = bool(b["testo_sentito"]) and b["testo_sentito"] not in testo
            if ok and not b.get("declassato"):
                b["declassato"] = "riascoltato senza prompt: nessun problema"
        declassati = [b for b in bloccanti if b.get("declassato")]
        for b in declassati:
            bloccanti.remove(b)
            avvisi.append({**b, "problema": b["problema"] + "_(variante_di_whisper)"})

    # 2. energia ai tagli ----------------------------------------------------------------
    # soglia relativa al parlato: bloccante solo se il livello al taglio è sopra (p90 della voce − taglio_sotto_voce_db).
    # Il fondo del gate della camera (−83 dB) non è il rumore tra le frasi (−58 dB nella sorgente): contano i dB sotto la voce.
    mask_v = np.zeros(len(db), dtype=bool)
    for w in fin["parole"]:
        mask_v[max(0, int(w["s"] / 0.01)):int(w["e"] / 0.01) + 1] = True
    p90_voce = float(np.percentile(db[mask_v], 90)) if mask_v.any() else float(np.percentile(db, 90))
    soglia = p90_voce - qcc["taglio_sotto_voce_db"]
    n30 = int(round(qcc["taglio_finestra_s"] / 0.01))
    tagli_ok, coartic, da_verificare = [], [], []
    for n, t in enumerate(tagli):
        # prima del taglio: ultimi 30 ms (meno gli ultimi 5, già in dissolvenza); dopo: primi 12 ms. Un attacco netto
        # (voce che parte 20 ms dopo il taglio) non conta: conta solo se il taglio cade DENTRO la voce.
        prima = rms_db(t["t_video"] - qcc["taglio_finestra_s"], t["t_video"] - 0.005)
        dopo = rms_db(t["t_video"], t["t_video"] + 0.012)
        rec = {"n": n + 1, "t_video": round(t["t_video"], 3), "src_out": t["src_out"], "src_in": t["src_in"],
               "db_prima": round(prima, 1), "db_dopo": round(dopo, 1), "flag": t["flag"]}
        if t["flag"] == "coarticolazione":
            coartic.append(rec)
        elif prima > soglia + qcc.get("tolleranza_taglio_db", 0.0) or dopo > soglia + qcc.get("tolleranza_taglio_db", 0.0):
            bloccanti.append({"controllo": "energia_taglio", "problema": "voce_al_taglio", "soglia_db": round(soglia, 1), **rec})
        elif prima > soglia or dopo > soglia:  # dentro la tolleranza di misura (la soglia è una stima): elencato, non bloccante
            avvisi.append({"controllo": "energia_taglio", "problema": "vicino_alla_soglia", "soglia_db": round(soglia, 1), **rec})
        tagli_ok.append(rec)
        # bassa confidenza di allineamento vicino al taglio → da verificare a orecchio
        for w in bordi["attese"]:
            pw = att_par[w["i"]]
            if pw["conf"] < qcc["conf_bassa_parola"] and (abs(pw["e"] - t["src_out"]) < qcc["vicinanza_taglio_s"]
                                                          or abs(pw["s"] - t["src_in"]) < qcc["vicinanza_taglio_s"]):
                da_verificare.append({"taglio": n + 1, "t_video": rec["t_video"], "parola": pw["w"], "conf": pw["conf"]})

    # 3. pause lunghe e respiri ----------------------------------------------------------
    voce = db > floor + cfg["bordi"]["fine_sopra_rumore_db"]  # stessa soglia con cui il motore decide dove finisce la voce
    f0, f1 = int(round((offset + 0.2) / 0.01)), int(round((offset + dur_m - 0.2) / 0.01))
    f1 = min(f1, len(voce))
    f, lim = f0, int(round(cfg["pausa_max_qc_s"] / 0.01))
    pause = []
    while f < f1:
        if voce[f]:
            f += 1
            continue
        g = f
        while g < f1 and not voce[g]:
            g += 1
        if g - f > lim:
            pause.append({"t_video": round(f * 0.01, 2), "durata": round((g - f) * 0.01, 2)})
        f = g
    for p in pause:
        bloccanti.append({"controllo": "pausa", "problema": "silenzio_oltre_limite", "limite_s": cfg["pausa_max_qc_s"], **p})
    def t_sorgente(tm):  # secondi del montato → secondi sorgente
        acc = 0.0
        for sg in seg_src:
            d_ = sg["out"] - sg["in"]
            if acc - 1e-3 <= tm <= acc + d_ + 1e-3:
                return sg["in"] + tm - acc
            acc += d_
        return None
    resp_src = [t_ for t_ in src["tratti"] if t_["tipo"] == "respiro"]
    for tr in fin["tratti"]:
        if offset <= tr["s"] <= offset + dur_m:
            if tr["tipo"] == "respiro":
                # un respiro è vero se il suo punto nella SORGENTE cade in un respiro della sorgente; altrimenti è una
                # parte non intonata di una parola (s, f…) o fruscio: avviso
                ts_ = t_sorgente(tr["s"] + 0.5 * (tr["e"] - tr["s"]) - offset - lat)
                vero = ts_ is not None and any(r_["s"] - 0.03 <= ts_ <= r_["e"] + 0.03 for r_ in resp_src)
                rec_ = {"controllo": "respiro", "problema": "respiro_rimasto" if vero else "tratto_non_intonato_non_respiro_in_sorgente",
                        "t_video": tr["s"], "durata": round(tr["e"] - tr["s"], 2)}
                (bloccanti if vero else avvisi).append(rec_)
            elif tr["tipo"] == "voce_non_trascritta":
                avvisi.append({"controllo": "voce", "problema": "voce_non_trascritta_nel_finale", "t_video": tr["s"], "durata": round(tr["e"] - tr["s"], 2)})

    # 4. parole vietate ------------------------------------------------------------------
    vietate = set(qcc["vietate"])
    numeri = {norm(str(n)) for n in range(1, 41)} if num2words else set()
    for k, w in enumerate(sent_w):
        n = norm(w["w"])
        if n in vietate - {"idea"} or (n == "idea" and k + 1 < len(sent_w) and norm(sent_w[k + 1]["w"]) in numeri):
            bloccanti.append({"controllo": "vietate", "problema": "parola_vietata", "parola": w["w"], "t_video": round(w["s"], 2)})

    # 5. loudness, true peak, durata ----------------------------------------------------
    ln, du = loudness(video), durate(video)
    if ln["lufs"] is not None and abs(ln["lufs"] - cfg["lufs"]) > qcc["lufs_tolleranza"]:
        bloccanti.append({"controllo": "loudness", "problema": "lufs_fuori_target", "misurato": ln["lufs"], "target": cfg["lufs"]})
    if ln["true_peak"] is not None and ln["true_peak"] > -1.0:
        bloccanti.append({"controllo": "loudness", "problema": "true_peak_oltre_-1", "misurato": ln["true_peak"]})
    if "audio" in du and "video" in du and abs(du["audio"] - du["video"]) > qcc["durata_tolleranza_frame"] / du["fps"] + 1e-3:
        bloccanti.append({"controllo": "durata", "problema": "audio_e_video_di_durata_diversa", **du})

    if abs(lat) > 0.08:
        bloccanti.append({"controllo": "sync", "problema": "audio_sfasato_dal_video", "latenza_ms": round(lat * 1000)})
    elif abs(lat) > 0.03:
        avvisi.append({"controllo": "sync", "problema": "audio_in_ritardo_sul_video_(filtri_render_audio)", "latenza_ms": round(lat * 1000)})
    rep = {"video": str(video), "profilo": profilo, "offset": offset, "esito": "FALLITO" if bloccanti else "OK",
           "latenza_audio_ms": round(lat * 1000), "p90_voce_db": round(p90_voce, 1), "soglia_taglio_db": round(soglia, 1), "rumore_finale_db": round(floor, 1), "guadagno_db": round(guadagno, 1), "n_tagli": len(tagli), "bloccanti": bloccanti, "avvisi": avvisi,
           "tagli": tagli_ok, "coarticolazione": coartic, "da_verificare": da_verificare,
           "loudness": ln, "durate": du, "parole_attese": len(att), "parole_sentite": len(sent)}
    C.salva_json(rep, prj / "qc_report.json")
    if html_estratti:
        scrivi_html(prj, video, rep, bordi, out_dir)
    return rep


# ------------------------------------------------------------------ HTML

def scrivi_html(prj, video, rep, bordi, out_dir):
    moti = {round(b["t"], 3): b["tipo"] for b in bordi["bordi"] if b["tipo"] in ("pausa", "respiro")}
    righe = []
    for t in rep["tagli"]:
        n = t["n"]
        a = max(0.0, t["t_video"] - 2.0)
        fn = f"taglio_{n:03d}.mp3"
        _run([C.ffmpeg_bin(), "-y", "-v", "error", "-ss", f"{a:.3f}", "-t", "4", "-i", str(video), "-vn", "-ac", "1", "-b:a", "64k", str(out_dir / fn)])
        motivo = moti.get(round(t["src_out"], 3), "scarto di riprese/parole")
        cls = ' class="flag"' if t["flag"] else ""
        righe.append(f"<tr{cls}><td>{n}</td><td>{t['t_video']:.2f}</td><td>{t['src_out']:.2f} → {t['src_in']:.2f}</td>"
                     f"<td>{html.escape(motivo)}{' · ' + t['flag'] if t['flag'] else ''}</td><td>{t['db_prima']} / {t['db_dopo']}</td>"
                     f"<td><audio controls preload=\"none\" src=\"qc_v3/{fn}\"></audio></td></tr>")
    grandi = sorted(rep["tagli"], key=lambda t: t["src_in"] - t["src_out"], reverse=True)[:12]
    foto = []
    for t in sorted(grandi, key=lambda t: t["n"]):
        fn = f"foto_taglio_{t['n']:03d}.jpg"
        _run([C.ffmpeg_bin(), "-y", "-v", "error", "-ss", f"{t['t_video'] + 0.05:.3f}", "-i", str(video), "-frames:v", "1", "-vf", "scale=320:-1", str(out_dir / fn)])
        foto.append(f"<figure><img src=\"qc_v3/{fn}\"><figcaption>taglio {t['n']} · {t['t_video']:.1f}s</figcaption></figure>")

    def lista(titolo, xs):
        if not xs:
            return f"<h3>{titolo}: nessuno</h3>"
        return f"<h3>{titolo} ({len(xs)})</h3><pre>{html.escape(json.dumps(xs, ensure_ascii=False, indent=1))}</pre>"
    colore = "#1b7f3b" if rep["esito"] == "OK" else "#b3261e"
    (prj / "qc_report.html").write_text(f"""<!doctype html><meta charset="utf-8"><title>QC v3 — {html.escape(Path(rep['video']).name)}</title>
<style>body{{font:14px system-ui;margin:20px}}table{{border-collapse:collapse}}td,th{{border:1px solid #ccc;padding:3px 8px}}
tr.flag{{background:#fff3cd}}figure{{display:inline-block;margin:4px}}pre{{background:#f5f5f5;padding:8px;max-height:300px;overflow:auto}}</style>
<h1 style="color:{colore}">QC {rep['esito']} — {html.escape(Path(rep['video']).name)}</h1>
<p>{rep['n_tagli']} tagli · parole attese {rep['parole_attese']}, sentite {rep['parole_sentite']} · rumore {rep['rumore_finale_db']} dB ·
{rep['loudness']['lufs']} LUFS, true peak {rep['loudness']['true_peak']} dBFS · durata video {rep['durate'].get('video')} s, audio {rep['durate'].get('audio')} s</p>
{lista('Bloccanti', rep['bloccanti'])}{lista('Tagli coarticolazione - decide l umano', rep['coarticolazione'])}
{lista('Da verificare (bassa confidenza vicino al taglio)', rep['da_verificare'])}{lista('Avvisi', rep['avvisi'])}
<h2>Fotogrammi ai tagli più grandi</h2>{''.join(foto)}
<h2>Tagli (audio ±2 s dal finale)</h2><table><tr><th>#</th><th>t video</th><th>sorgente</th><th>motivo</th><th>dB prima/dopo</th><th>ascolta</th></tr>{''.join(righe)}</table>""", encoding="utf-8")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("progetto")
    ap.add_argument("video")
    ap.add_argument("--offset", type=float)
    ap.add_argument("--piano", help="piano della lezione: l'offset è la durata dell'intro")
    ap.add_argument("--profilo", choices=["verticali", "lezioni"])
    ap.add_argument("--senza-html", action="store_true")
    a = ap.parse_args()
    off = a.offset
    if off is None:
        off = 0.0
        if a.piano:
            p = C.carica_json(C.percorso_progetto(a.progetto) / a.piano)
            off = float((p.get("intro") or {}).get("props", {}).get("durata_s", 0))
    rep = esegui(a.progetto, a.video, off, a.profilo, not a.senza_html)
    print(f"QC {rep['esito']}: {len(rep['bloccanti'])} bloccanti, {len(rep['avvisi'])} avvisi, "
          f"{len(rep['coarticolazione'])} coarticolazione, {len(rep['da_verificare'])} da verificare")
    for b in rep["bloccanti"][:30]:
        print("  X", {k: v for k, v in b.items() if k not in ("attese", "sentite")})
    sys.exit(1 if rep["bloccanti"] else 0)


if __name__ == "__main__":
    main()
