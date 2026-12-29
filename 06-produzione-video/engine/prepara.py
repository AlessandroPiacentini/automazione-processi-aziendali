"""Prepara un video per il montaggio.

Uso: python prepara.py SORGENTE [--nome NOME] [--script SCRIPT.md] [--schermo SCHERMO.mp4] [--modello large-v3]

Crea 2_in_lavorazione/NOME/ con:
  progetto.json      metadati e percorsi
  audio16k.wav       audio per analisi
  proxy.mp4          copia leggera 960x540 per i fotogrammi
  trascrizione.json  output grezzo di whisper
  parole.json        parole con tempi e probabilità
  frasi.txt          trascrizione leggibile con tempi e pause (per decidere i tagli)
  analisi.json/.md   pause, marcatori, riprese, intercalari, parole incerte, confronto con lo script
  livelli.json       inviluppo audio in dB ogni 20 ms
  (schermo) offset di sincronizzazione della registrazione schermo rispetto all'iPhone
"""
from __future__ import annotations

import argparse
import re
import sys
import time
import wave
from pathlib import Path

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parent))
from geco.common import (ROOT, LAVORAZIONE, ffmpeg, probe, video_encoder, save_json, load_json, fmt_t, IS_WIN)  # noqa: E402
from geco import analisi as an  # noqa: E402


def trascrivi(audio: Path, modello: str) -> dict:
    if IS_WIN:
        from transcribe_cli import transcribe
        return transcribe(audio, modello, "it")
    from faster_whisper import WhisperModel  # fallback CPU (test fuori dal PC)
    m = WhisperModel(modello if modello != "large-v3" else "small", device="cpu", compute_type="int8")
    segs, info = m.transcribe(str(audio), language="it", word_timestamps=True, vad_filter=True)
    out = [{"start": s.start, "end": s.end, "text": s.text.strip(),
            "words": [{"word": w.word, "start": w.start, "end": w.end, "prob": w.probability} for w in s.words]}
           for s in segs]
    return {"model": "cpu", "duration": info.duration, "segments": out}


def livelli(wav: Path, passo: float = 0.02) -> list:
    with wave.open(str(wav)) as w:
        sr = w.getframerate()
        a = np.frombuffer(w.readframes(w.getnframes()), dtype=np.int16).astype(np.float32) / 32768
    n = int(sr * passo)
    k = len(a) // n
    rms = np.sqrt((a[:k * n].reshape(k, n) ** 2).mean(axis=1) + 1e-12)
    return [round(float(x), 1) for x in 20 * np.log10(rms)]


def silenzi(wav: Path, soglia: str = "-38dB", durata: float = 0.25) -> list:
    r = ffmpeg(["-i", wav, "-af", f"silencedetect=noise={soglia}:d={durata}", "-f", "null", "-"], capture=True)
    st = [float(x) for x in re.findall(r"silence_start: ([\d.]+)", r.stderr)]
    en = [float(x) for x in re.findall(r"silence_end: ([\d.]+)", r.stderr)]
    return [{"da": round(s, 3), "a": round(e, 3)} for s, e in zip(st, en)]


def offset_sync(wav_rif: Path, wav_altro: Path, max_s: float = 120.0) -> dict:
    """Offset (secondi) da sommare ai tempi della registrazione schermo per allinearli all'iPhone (cross-correlazione)."""
    def env(p):
        with wave.open(str(p)) as w:
            sr = w.getframerate()
            a = np.frombuffer(w.readframes(w.getnframes()), dtype=np.int16).astype(np.float32)
        n = sr // 100  # 10 ms
        k = len(a) // n
        e = np.abs(a[:k * n]).reshape(k, n).mean(axis=1)
        e = (e - e.mean()) / (e.std() + 1e-9)
        return e
    a, b = env(wav_rif), env(wav_altro)
    n = 1 << int(np.ceil(np.log2(len(a) + len(b))))
    c = np.fft.irfft(np.fft.rfft(a, n) * np.conj(np.fft.rfft(b, n)), n)
    c = np.concatenate([c[-(len(b) - 1):], c[:len(a)]])
    lags = np.arange(-(len(b) - 1), len(a))
    lim = np.abs(lags) <= int(max_s * 100)
    k = np.argmax(c[lim])
    lag = lags[lim][k]
    conf = float(c[lim][k] / (np.sqrt((a ** 2).sum() * (b ** 2).sum()) + 1e-9))
    return {"offset_s": round(lag / 100, 3), "confidenza": round(conf, 3)}


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("sorgente")
    ap.add_argument("--nome")
    ap.add_argument("--script")
    ap.add_argument("--schermo")
    ap.add_argument("--modello", default="large-v3")
    ap.add_argument("--solo-analisi", action="store_true", help="riusa audio e trascrizione già fatti")
    a = ap.parse_args()

    src = Path(a.sorgente)
    src = (ROOT / src) if not src.is_absolute() else src
    nome = a.nome or src.stem
    prj = LAVORAZIONE / nome
    prj.mkdir(parents=True, exist_ok=True)
    t0 = time.time()

    info = probe(src)
    print("sorgente:", info, flush=True)
    wav = prj / "audio16k.wav"
    if a.solo_analisi and (prj / "trascrizione.json").exists():
        tr = load_json(prj / "trascrizione.json")
    else:
        ffmpeg(["-i", src, "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", wav])
        ffmpeg(["-i", src, "-an", "-vf", "scale=960:-2,fps=15"] + video_encoder("bozza") + [prj / "proxy.mp4"])
        tr = trascrivi(wav, a.modello)
        save_json(prj / "trascrizione.json", tr)
    words = an.flatten(tr)
    save_json(prj / "parole.json", words)

    sil = silenzi(wav)
    liv = livelli(wav)
    save_json(prj / "livelli.json", {"passo": 0.02, "db": liv})

    fr = an.frasi(words, silenzi=sil)
    res = {
        "durata": info["durata"],
        "silenzi": sil,
        "pause_lunghe": [s for s in sil if s["a"] - s["da"] >= 0.8],
        "marcatori": an.marcatori(words),
        "riprese": an.riprese(fr, words),
        "intercalari": an.intercalari(words),
        "incerte": an.parole_incerte(words),
    }
    script_txt = None
    if a.script:
        sp = Path(a.script)
        sp = (ROOT / sp) if not sp.is_absolute() else sp
        script_txt = sp.read_text(encoding="utf-8")
        res["script"] = an.confronto_script(words, script_txt)

    sync = None
    if a.schermo:
        sch = Path(a.schermo)
        sch = (ROOT / sch) if not sch.is_absolute() else sch
        wav2 = prj / "schermo16k.wav"
        ffmpeg(["-i", sch, "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", wav2])
        sync = offset_sync(wav, wav2)
        sync["file"] = str(sch)
        sync["info"] = probe(sch)
        res["sync_schermo"] = sync

    save_json(prj / "analisi.json", res)
    save_json(prj / "progetto.json", {"nome": nome, "sorgente": str(src), "info": info,
                                      "script": a.script, "schermo": sync, "creato": time.strftime("%Y-%m-%d %H:%M")})

    # frasi.txt: il documento su cui si decide il montaggio
    righe = [f"# {nome} — durata {fmt_t(info['durata'])} — {len(words)} parole", ""]
    for f in fr:
        p = f" ⏸{f['pausa_dopo']:.1f}s" if f["pausa_dopo"] and f["pausa_dopo"] >= 0.45 else ""
        righe.append(f"[{f['id']:03d}] {f['da']:8.2f}-{f['a']:8.2f}  {f['testo']}{p}")
    (prj / "frasi.txt").write_text("\n".join(righe), encoding="utf-8")

    md = [f"# Analisi {nome}", "", f"Durata {fmt_t(info['durata'])}, {len(words)} parole, {len(fr)} frasi.", ""]
    for k in ("marcatori", "riprese", "intercalari", "incerte", "pause_lunghe"):  # silenzi solo nel json
        md.append(f"## {k} ({len(res[k])})")
        for x in res[k][:200]:
            md.append(f"- {fmt_t(x['da'])}–{fmt_t(x['a'])} " + " ".join(
                f"{kk}: {vv}" for kk, vv in x.items() if kk not in ("da", "a", "i0", "i1", "tipo")))
        md.append("")
    if "script" in res:
        s = res["script"]
        md += [f"## Confronto con lo script (somiglianza {s['copertura_script']})", "### Script non detto"]
        md += [f"- vicino a {fmt_t(x['vicino_a'])}: {x['script']}" for x in s["script_non_detto"]]
        md += ["### Detto fuori script"] + [f"- {fmt_t(x['da'])}: {x['parlato']}" for x in s["fuori_script"]]
    if sync:
        md += ["", f"## Sincronizzazione schermo: offset {sync['offset_s']} s (confidenza {sync['confidenza']})"]
    (prj / "analisi.md").write_text("\n".join(md), encoding="utf-8")
    print(f"OK {prj} in {time.time() - t0:.0f}s", flush=True)


if __name__ == "__main__":
    main()
