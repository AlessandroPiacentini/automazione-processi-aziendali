"""Video brevi verticali 9:16 (Reels, TikTok, Shorts).

Uso: python verticale.py 2_in_lavorazione/NOME/verticale.json

Piano (tempi = secondi del file sorgente iPhone, salvo dove indicato):
{
  "sorgente": "...",                      # opzionale (altrimenti progetto.json)
  "uscita": "3_da_rivedere/NOME.mp4",
  "segmenti": [{"in": 3.2, "out": 9.8}, ...],
  "zoom_salti": 1.15,
  "titolo": {"testo": "Gancio in alto", "a": 3.0},              # tempi del video montato
  "parole_da_nascondere": ["esempio"],                           # opzionale
  "inserti": [{"file": "...", "da": 12.0, "a": 20.0, "t_file": 400.0,
               "crop": [x, y, w, h], "y": 140}],                 # schermo/clip nella metà alta
  "audio": {"pulizia": true, "lufs": -14}
}
"""
from __future__ import annotations

import argparse
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import render as R  # noqa: E402
from geco.common import ROOT, DA_RIVEDERE, ffmpeg, video_encoder, load_json, save_json, ff_path, fmt_t, filtro_da_file, ASSETS  # noqa: E402

VW, VH, FPS = 1080, 1920, 30


def ass_vert(righe, titolo, path: Path):
    head = f"""[Script Info]
ScriptType: v4.00+
PlayResX: {VW}
PlayResY: {VH}
WrapStyle: 0

[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Sub,Inter ExtraBold,82,&H00FFFFFF,&H00FFFFFF,&H001C100A,&H96000000,1,0,0,0,100,100,0,0,1,7,3,2,70,70,380,1
Style: Tit,Inter ExtraBold,66,&H001C100A,&H001C100A,&H0097DC3D,&H0097DC3D,1,0,0,0,100,100,0,0,3,22,0,8,90,90,170,1

[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
"""
    ev = [f"Dialogue: 0,{R.ass_time(a)},{R.ass_time(b)},Sub,,0,0,0,,{t}" for a, b, t in righe]
    if titolo:
        ev.append(f"Dialogue: 1,{R.ass_time(titolo.get('da', 0))},{R.ass_time(titolo['a'])},Tit,,0,0,0,,{titolo['testo']}")
    path.write_text(head + "\n".join(ev) + "\n", encoding="utf-8")


def gruppi(parole, segmenti, m, nascondi, correzioni=None):
    correzioni = correzioni or {}
    kept = []
    for w in parole:
        # whisper allunga le parole sulle pause: conta la parte finale della parola
        a0, b0 = max(w["s"], w["e"] - 0.35), w["e"]
        if any(min(b0, s["out"]) - max(a0, s["in"]) > min(0.08, 0.5 * (b0 - a0)) for s in segmenti):
            kept.append({"w": w["w"].strip(), "s": m(max(w["s"], a0)), "e": m(w["e"], "indietro")})
    # correzioni del testo (anche su più parole): {"una e -specialist": "un AI specialist", "CiaGPT": "ChatGPT"}
    def norm(x):
        return x.lower().strip(".,?!;:")
    for chiave, sost in sorted(correzioni.items(), key=lambda kv: -len(kv[0].split())):
        toks = chiave.split()
        i = 0
        while i <= len(kept) - len(toks):
            if [norm(x["w"]) for x in kept[i:i + len(toks)]] == [norm(t) for t in toks]:
                coda = kept[i + len(toks) - 1]["w"]
                punt = coda[len(coda.rstrip(".,?!;:")):]
                kept[i:i + len(toks)] = [{"w": sost + punt, "s": kept[i]["s"], "e": kept[i + len(toks) - 1]["e"]}]
            i += 1
    out, cur = [], []
    for w in kept:
        if cur and (len(cur) >= 3 or len(" ".join(x["w"] for x in cur + [w])) > 18
                    or w["s"] - cur[-1]["e"] > 0.4 or cur[-1]["w"].endswith((".", "?", "!", ","))):
            out.append(cur)
            cur = []
        cur.append(w)
    if cur:
        out.append(cur)
    res = []
    for k, g in enumerate(out):
        a, b = g[0]["s"], g[-1]["e"] + 0.15
        if k + 1 < len(out):
            b = min(b, out[k + 1][0]["s"] - 0.01)
        t = " ".join(x["w"] for x in g).replace(" '", "'")
        for p in nascondi:
            t = t.replace(p, "")
        res.append((a, b, t.strip()))
    return res


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("piano")
    ap.add_argument("--bozza", action="store_true")
    a = ap.parse_args()
    t_inizio = time.time()
    pp = Path(a.piano)
    pp = ROOT / pp if not pp.is_absolute() else pp
    prj = pp.parent
    piano = load_json(pp)
    progetto = load_json(prj / "progetto.json")
    src = Path(piano.get("sorgente") or progetto["sorgente"])
    src = ROOT / src if not src.is_absolute() else src
    out = Path(piano.get("uscita") or (DA_RIVEDERE / f"{prj.name}.mp4"))
    out = ROOT / out if not out.is_absolute() else out
    out.parent.mkdir(parents=True, exist_ok=True)

    R.W, R.H = VW, VH  # crop_zoom e affini lavorano in verticale
    segmenti = sorted(piano["segmenti"], key=lambda s: s["in"])
    for s in segmenti:
        s["in"] = round(round(s["in"] * FPS) / FPS, 4)
        s["out"] = round(round(s["out"] * FPS) / FPS, 4)
    R.zoom_automatici(segmenti, piano.get("zoom_salti", 1.15))
    m = R.Mappa(segmenti)
    print(f"segmenti {len(segmenti)}, durata {fmt_t(m.durata)}", flush=True)

    audio = R.render_audio(src, segmenti, piano, prj)
    parole = load_json(prj / "parole.json")
    # ritocchi dei tempi di whisper: [{"vicino": 64.5, "s": 64.12, "e": 64.42}]
    for r in piano.get("ritocchi_parole", []):
        w = min(parole, key=lambda w: abs(w["s"] - r["vicino"]))
        w["s"], w["e"] = r["s"], r["e"]
    righe = gruppi(parole, segmenti, m, piano.get("parole_da_nascondere", []), piano.get("correzioni", {}))
    ass = prj / "verticale.ass"
    ass_vert(righe, piano.get("titolo"), ass)
    R.scrivi_sottotitoli([(x, y, t) for x, y, t in righe], prj / "_v_tmp.ass", out.with_suffix(".srt"))

    sel = R.unione(f"between(t,{s['in'] - 0.001:.3f},{s['out'] - 0.002:.3f})" for s in segmenti)
    hdr = R.filtro_hdr(src)
    args, fc = ["-i", src], []
    fc.append(f"[0:v]fps={FPS},select='{sel}',setpts=N/({FPS}*TB),"
              f"scale={VW}:{VH}:force_original_aspect_ratio=increase:flags=lanczos,crop={VW}:{VH},setsar=1,"
              f"{hdr}format=yuv420p[c0]")
    zs = [s for s in segmenti if s.get("zoom", 1.0) > 1.0001]
    if zs:
        en = R.unione(f"between(t,{m(s['in']):.3f},{m(s['out'], 'indietro') - 0.001:.3f})" for s in zs)
        fc.append(f"[c0]split=2[cA][cB];[cB]{R.crop_zoom(zs[0]['zoom'], [0.5, 0.4]).lstrip(',')},setsar=1[cZ];"
                  f"[cA][cZ]overlay=enable='{en}'[cur0]")
    else:
        fc.append("[c0]null[cur0]")
    cur, idx = "cur0", 1
    for k, ins in enumerate(piano.get("inserti", [])):
        f = Path(ins["file"])
        f = ROOT / f if not f.is_absolute() else f
        off = float(ins["da"]) - float(ins["t_file"])
        x, y, w, h = ins.get("crop", [0, 0, 1920, 1080])
        t0, t1 = m(ins["da"]), m(ins["a"], "indietro")
        args += ["-i", f]
        fc.append(f"[{idx}:v]setpts=PTS+({off:.3f})/TB,fps={FPS}:start_time=0,select='{sel}',setpts=N/({FPS}*TB),"
                  f"crop={w}:{h}:{x}:{y},scale={VW - 60}:-2:flags=lanczos,setsar=1,format=yuv420p[ins{k}]")
        fc.append(f"[{cur}][ins{k}]overlay=x=30:y={ins.get('y', 140)}:enable='between(t,{t0:.3f},{t1:.3f})'[ov{k}]")
        cur, idx = f"ov{k}", idx + 1
    fonts = ASSETS / "font"
    fc.append(f"[{cur}]subtitles='{ff_path(ass)}':fontsdir='{ff_path(fonts)}',format=yuv420p[vout]")
    args += ["-i", audio]
    script = prj / "filtro_v.txt"
    script.write_text(";\n".join(fc), encoding="utf-8")
    ffmpeg(args + filtro_da_file(script) + ["-map", "[vout]", "-map", f"{idx}:a", "-r", str(FPS)]
           + video_encoder("bozza" if a.bozza else "alta")
           + ["-c:a", "aac", "-b:a", "192k", "-t", f"{m.durata:.3f}", "-movflags", "+faststart", out])
    save_json(prj / "render_v.json", {"uscita": str(out), "segmenti": segmenti, "tagli": m.tagli(), "offset_corpo": 0})
    print(f"OK {out} ({fmt_t(m.durata)}) in {time.time() - t_inizio:.0f}s", flush=True)


if __name__ == "__main__":
    main()
