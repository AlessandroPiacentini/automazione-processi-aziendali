"""Controllo qualità di un video montato.

Uso: python qc.py 2_in_lavorazione/NOME [--trascrivi]

Produce in 2_in_lavorazione/NOME/qc/:
  qc.md / qc.json          esito: loudness, picchi, neri, fermi immagine, tagli a metà parola, testo perso
  tagli_N.jpg               fotogramma prima/dopo ogni taglio (per la revisione visiva)
"""
from __future__ import annotations

import argparse
import difflib
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from geco.common import ROOT, ffmpeg, probe, load_json, save_json, fmt_t, IS_WIN  # noqa: E402
from geco.analisi import norm  # noqa: E402


def loudness(f: Path) -> dict:
    r = ffmpeg(["-i", f, "-vn", "-af", "ebur128=peak=true", "-f", "null", "-"], capture=True)
    i = re.findall(r"I:\s+(-?[\d.]+) LUFS", r.stderr)
    tp = re.findall(r"Peak:\s+(-?[\d.]+) dBFS", r.stderr)
    return {"lufs": float(i[-1]) if i else None, "true_peak": float(tp[-1]) if tp else None}


def difetti_video(f: Path) -> dict:
    r = ffmpeg(["-i", f, "-an", "-vf", "fps=10,blackdetect=d=0.3:pix_th=0.08,freezedetect=n=0.002:d=1.5",
                "-f", "null", "-"], capture=True)
    neri = re.findall(r"black_start:([\d.]+) black_end:([\d.]+)", r.stderr)
    fermi = re.findall(r"freeze_start: ([\d.]+)", r.stderr)
    return {"neri": [[float(a), float(b)] for a, b in neri], "fermi_immagine": [float(x) for x in fermi]}


def provini(f: Path, tagli: list, qdir: Path) -> list:
    from PIL import Image, ImageDraw, ImageFont
    tw, th = 384, 216
    files, per = [], 12
    try:
        font = ImageFont.truetype("arial.ttf" if IS_WIN else "DejaVuSans.ttf", 18)
    except Exception:
        font = ImageFont.load_default()
    tmp = qdir / "_frame.jpg"
    for p in range(0, len(tagli), per):
        gruppo = tagli[p:p + per]
        sheet = Image.new("RGB", (tw * 2 + 30, (th + 34) * len(gruppo) + 10), (20, 22, 28))
        d = ImageDraw.Draw(sheet)
        for k, c in enumerate(gruppo):
            y = 10 + k * (th + 34)
            d.text((10, y), f"taglio {p + k + 1} @ {fmt_t(c)}", fill=(230, 230, 230), font=font)
            for j, t in enumerate((max(0, c - 0.15), c + 0.10)):
                ffmpeg(["-ss", f"{t:.3f}", "-i", f, "-frames:v", "1", "-vf", f"scale={tw}:{th}", tmp])
                sheet.paste(Image.open(tmp).convert("RGB"), (10 + j * (tw + 10), y + 26))
        out = qdir / f"tagli_{p // per + 1}.jpg"
        sheet.save(out, quality=85)
        files.append(str(out))
    tmp.unlink(missing_ok=True)
    return files


def tagli_meta_parola(segmenti: list, parole: list, livelli: dict | None) -> list:
    """Bordo di un segmento dentro una parola E con audio sopra la soglia del silenzio
    (whisper allunga le parole sopra le pause: il solo confronto con i tempi dà falsi allarmi)."""
    res = []
    db = (livelli or {}).get("db", [])
    passo = (livelli or {}).get("passo", 0.02)

    def livello(t):
        if not db:
            return 0.0
        i0, i1 = int((t - 0.04) / passo), int((t + 0.04) / passo) + 1
        v = db[max(0, i0):max(0, i1)]
        return max(v) if v else -99.0

    for s in segmenti:
        for bordo, lato in ((s["in"], "inizio"), (s["out"], "fine")):
            lv = livello(bordo)
            if lv < -38:
                continue
            for w in parole:
                if w["s"] + 0.03 < bordo < w["e"] - 0.03:
                    res.append({"bordo": lato, "t_sorgente": bordo, "parola": w["w"], "livello_db": lv})
    return res


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("progetto")
    ap.add_argument("--trascrivi", action="store_true")
    ap.add_argument("--render", default="render.json")
    a = ap.parse_args()
    prj = Path(a.progetto)
    prj = ROOT / prj if not prj.is_absolute() else prj
    rj = load_json(prj / a.render)
    f = Path(rj["uscita"])
    qdir = prj / "qc"
    qdir.mkdir(exist_ok=True)
    parole = load_json(prj / "parole.json") if (prj / "parole.json").exists() else []

    res = {"file": str(f), "info": probe(f), "audio": loudness(f), "video": difetti_video(f),
           "tagli": len(rj["tagli"]),
           "tagli_meta_parola": tagli_meta_parola(rj["segmenti"], parole,
                                                  load_json(prj / "livelli.json") if (prj / "livelli.json").exists() else None)}
    res["provini"] = provini(f, rj["tagli"], qdir)

    if a.trascrivi and parole:
        wav = qdir / "uscita16k.wav"
        ffmpeg(["-i", f, "-vn", "-ac", "1", "-ar", "16000", wav])
        from prepara import trascrivi
        from geco.analisi import flatten
        got = [w["n"] for w in flatten(trascrivi(wav, "large-v3"))]
        exp, exp_t = [], []
        cum, off = 0.0, rj.get("offset_corpo", 0.0)
        for s in rj["segmenti"]:
            for w in parole:
                mid = (w["s"] + w["e"]) / 2
                if s["in"] <= mid <= s["out"]:
                    exp.append(w["n"])
                    exp_t.append(off + cum + (mid - s["in"]))
            cum += s["out"] - s["in"]
        sm = difflib.SequenceMatcher(None, exp, got, autojunk=False)
        vicino = []
        for op, a0, a1, b0, b1 in sm.get_opcodes():
            if op in ("delete", "replace") and a1 > a0:
                t = exp_t[a0]
                if any(abs(t - c) <= 1.2 for c in rj["tagli"]):
                    vicino.append({"t": round(t, 2), "atteso": " ".join(exp[a0:a1]),
                                   "sentito": " ".join(got[b0:b1])})
        res["testo"] = {"somiglianza": round(sm.ratio(), 3), "differenze_ai_tagli": vicino}

    save_json(qdir / "qc.json", res)
    au, vi = res["audio"], res["video"]
    md = [f"# Controllo qualità — {prj.name}", "",
          f"- Durata: {fmt_t(res['info']['durata'])} · {res['info']['video']['w']}x{res['info']['video']['h']} "
          f"@ {res['info']['video']['fps']} fps",
          f"- Audio: {au['lufs']} LUFS (obiettivo −16), picco {au['true_peak']} dBTP (massimo −1)",
          f"- Tagli: {res['tagli']} · a metà parola: {len(res['tagli_meta_parola'])}",
          f"- Neri: {len(vi['neri'])} · fermi immagine: {len(vi['fermi_immagine'])}"]
    if "testo" in res:
        md.append(f"- Testo rispetto al previsto: somiglianza {res['testo']['somiglianza']}")
        md += [f"  - vicino al taglio {fmt_t(x['t'])}: atteso «{x['atteso']}», sentito «{x['sentito']}»"
               for x in res["testo"]["differenze_ai_tagli"]]
    md += [f"  - metà parola ({x['bordo']}): «{x['parola']}» a {fmt_t(x['t_sorgente'])} sorgente ({x['livello_db']} dB)"
           for x in res["tagli_meta_parola"]]
    md += ["", "Provini dei tagli: " + ", ".join(Path(x).name for x in res["provini"])]
    (qdir / "qc.md").write_text("\n".join(md), encoding="utf-8")
    print("\n".join(md))


if __name__ == "__main__":
    main()
