"""Monta un video a partire da un piano di montaggio (montaggio.json).

Uso: python render.py 2_in_lavorazione/NOME/montaggio.json [--bozza] [--solo-grafiche]

Piano (tempi = secondi del file sorgente iPhone):
{
  "sorgente": "...",                       # opzionale: altrimenti quello di progetto.json
  "uscita": "3_da_rivedere/NOME.mp4",       # opzionale
  "segmenti": [ {"in": 15.15, "out": 51.56, "zoom": 1.0, "centro": [0.5, 0.42]}, ... ],
  "zoom_salti": 1.12,                       # zoom alternato sui tagli veri (0 = disattivo)
  "schermo": {"file": "...", "offset_s": 3.2},   # opzionale, registrazione schermo da OBS
  "scene_schermo": [ {"da": src, "a": src, "layout": "schermo_pip"|"schermo", "zoom": [1.0, 0.5, 0.5]} ],
  "grafiche": [ {"id": "g1", "composizione": "Punti", "props": {...}, "da": src, "a": src,
                 "layout": "full_pip"|"full"|"overlay"} ],
  "sottotitoli": {"impressi": true},
  "audio": {"pulizia": true, "lufs": -16},
  "musica": {"file": "assets/musica/x.mp3", "db": -26},
  "intro": {"composizione": "Sigla", "props": {...}},
  "outro": {"composizione": "Chiusura", "props": {...}}
}
Nelle props delle grafiche ogni chiave che finisce in "_src" (tempo sorgente) viene convertita
in secondi relativi all'inizio della grafica, con lo stesso nome senza "_src".
"""
from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from geco.common import (ROOT, MOTION, ASSETS, DA_RIVEDERE, ffmpeg, probe, video_encoder, save_json, load_json,  # noqa: E402
                         run, tool, ff_path, fmt_t, filtro_da_file)

W, H, FPS = 1920, 1080, 30
PIP_W, PIP_H, PIP_M = 544, 306, 48
FADE = 0.3


# ------------------------------------------------------------------ tempi

class Mappa:
    """Converte tempi sorgente in tempi del video montato."""

    def __init__(self, segmenti):
        self.seg = []
        cum = 0.0
        for s in segmenti:
            d = s["out"] - s["in"]
            self.seg.append((s["in"], s["out"], cum))
            cum += d
        self.durata = cum

    def __call__(self, t: float, verso: str = "avanti") -> float:
        for a, b, c in self.seg:
            if a <= t <= b:
                return c + (t - a)
        # tempo dentro un taglio: aggancia al bordo più vicino nella direzione indicata
        if verso == "avanti":
            for a, b, c in self.seg:
                if a > t:
                    return c
            return self.durata
        best = 0.0
        for a, b, c in self.seg:
            if b < t:
                best = c + (b - a)
        return best

    def tagli(self):
        return [c for _, _, c in self.seg[1:]]


def converti_props(obj, m: Mappa, t0: float):
    if isinstance(obj, dict):
        out = {}
        for k, v in obj.items():
            if k.endswith("_src") and isinstance(v, (int, float)):
                out[k[:-4]] = round(max(0.0, m(v) - t0), 3)
            else:
                out[k] = converti_props(v, m, t0)
        return out
    if isinstance(obj, list):
        return [converti_props(x, m, t0) for x in obj]
    return obj


# ------------------------------------------------------------------ grafiche (Remotion)

def remotion_cli() -> Path:
    for c in (MOTION / "node_modules" / "@remotion" / "cli" / "remotion-cli.js",
              MOTION / "node_modules" / "@remotion" / "cli" / "dist" / "index.js"):
        if c.exists():
            return c
    raise RuntimeError("Remotion CLI non trovata in motion/node_modules")


def render_grafica(comp: str, props: dict, out: Path, alpha: bool) -> Path:
    props = dict(props)
    h = hashlib.sha1(json.dumps([comp, props, alpha], sort_keys=True).encode()).hexdigest()[:10]
    dest = out.with_name(f"{out.stem}_{h}{'.mov' if alpha else '.mp4'}")
    if dest.exists() and dest.stat().st_size > 1000:
        return dest
    pf = dest.with_suffix(".props.json")
    save_json(pf, props)
    cmd = [tool("node"), remotion_cli(), "render", "src/index.ts", comp, dest, f"--props={pf}",
           "--log=error", "--concurrency=50%"]
    if alpha:
        cmd += ["--codec=prores", "--prores-profile=4444", "--pixel-format=yuva444p10le", "--image-format=png"]
    else:
        cmd += ["--codec=h264", "--crf=16"]
    run(cmd, cwd=MOTION)
    return dest


def maschera_pip(path: Path, w=PIP_W, h=PIP_H, r=22) -> Path:
    if not path.exists():
        from PIL import Image, ImageDraw
        im = Image.new("L", (w, h), 0)
        ImageDraw.Draw(im).rounded_rectangle([0, 0, w - 1, h - 1], radius=r, fill=255)
        im.save(path)
    return path


# ------------------------------------------------------------------ sottotitoli

def ass_time(t: float) -> str:
    h, r = divmod(max(0.0, t), 3600)
    m, s = divmod(r, 60)
    return f"{int(h)}:{int(m):02d}:{s:05.2f}"


def srt_time(t: float) -> str:
    h, r = divmod(max(0.0, t), 3600)
    m, s = divmod(r, 60)
    return f"{int(h):02d}:{int(m):02d}:{int(s):02d},{int(round((s % 1) * 1000)):03d}"


def righe_sottotitoli(parole, segmenti, m: Mappa, max_car=42):
    kept = []
    for w in parole:
        mid = (w["s"] + w["e"]) / 2
        if any(s["in"] <= mid <= s["out"] for s in segmenti):
            kept.append({"w": w["w"], "s": m(w["s"]), "e": m(w["e"], "indietro")})
    out, cur = [], []
    for i, w in enumerate(kept):
        if cur:
            testo = " ".join(x["w"] for x in cur + [w])
            gap = w["s"] - cur[-1]["e"]
            if len(testo) > max_car or gap > 0.6 or cur[-1]["w"].endswith((".", "?", "!")):
                out.append(cur)
                cur = []
        cur.append(w)
    if cur:
        out.append(cur)
    res = []
    for k, r in enumerate(out):
        a = r[0]["s"]
        b = r[-1]["e"] + 0.25
        if k + 1 < len(out):
            b = min(b, out[k + 1][0]["s"] - 0.02)
        res.append((a, b, " ".join(x["w"] for x in r)))
    return res


def scrivi_sottotitoli(righe, ass: Path, srt: Path):
    head = f"""[Script Info]
ScriptType: v4.00+
PlayResX: {W}
PlayResY: {H}
WrapStyle: 2

[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Base,Inter SemiBold,50,&H00FFFFFF,&H00FFFFFF,&H64101A0A,&H8C101A0A,0,0,0,0,100,100,0,0,3,14,0,2,160,160,64,1

[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
"""
    ev = [f"Dialogue: 0,{ass_time(a)},{ass_time(b)},Base,,0,0,0,,{t}" for a, b, t in righe]
    ass.write_text(head + "\n".join(ev) + "\n", encoding="utf-8")
    srt.write_text("\n".join(f"{i}\n{srt_time(a)} --> {srt_time(b)}\n{t}\n" for i, (a, b, t) in enumerate(righe, 1)),
                   encoding="utf-8")


# ------------------------------------------------------------------ audio

def _room_tone(src, prj: Path, cfg: dict):
    """Room tone (engine/v3/roomtone.py) dal tratto più silenzioso della ripresa; None se disattivo o non disponibile."""
    if not cfg.get("room_tone", True):
        return None
    try:
        sys.path.insert(0, str(Path(__file__).resolve().parent / "v3"))
        import roomtone
        return roomtone.crea(src, prj, float(cfg.get("room_tone_finestra_s", 1.5)))
    except Exception as e:  # il montaggio non deve fermarsi per il room tone
        print(f"room tone non disponibile: {e}")
        return None


def _compensa_latenza(args_seg, fc_crudo, finale: Path, durata: float, prj: Path) -> float:
    """I filtri di render_audio (denoise, compressore, loudnorm) ritardano l'audio di 30–35 ms rispetto al video.
    Si misura il ritardo (engine/v3/latenza.py: audio grezzo concatenato vs finale) e si toglie dall'inizio,
    tenendo la durata (coda a silenzio). Ritorna il ritardo tolto, in secondi."""
    try:
        sys.path.insert(0, str(Path(__file__).resolve().parent / "v3"))
        import latenza
        script = prj / "filtro_audio_crudo.txt"
        script.write_text(";\n".join(fc_crudo), encoding="utf-8")
        crudo = prj / "audio_crudo16k.wav"
        ffmpeg(args_seg + filtro_da_file(script) + ["-map", "[cat]", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", crudo])
        trat = prj / "audio_finale16k.wav"
        ffmpeg(["-i", finale, "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", trat])
        lag = latenza.misura(crudo, trat)
        if lag >= 0.003:
            tmp = finale.with_name(finale.stem + "_comp.wav")
            ffmpeg(["-i", finale, "-af", f"atrim=start={lag:.5f},asetpts=PTS-STARTPTS,apad=whole_dur={durata:.4f}",
                    "-t", f"{durata:.4f}", "-c:a", "pcm_s16le", tmp])
            tmp.replace(finale)
            print(f"audio: ritardo dei filtri {lag * 1000:.1f} ms compensato", flush=True)
            return lag
    except Exception as e:  # il montaggio non deve fermarsi per la compensazione
        print(f"compensazione ritardo non disponibile: {e}", flush=True)
    return 0.0


def render_audio(src: Path, segmenti, piano, prj: Path) -> Path:
    cfg = piano.get("audio", {})
    args, fc = [], []
    fade = float(cfg.get("fade_s", 0.010))  # v3: dissolvenza di 10 ms ai bordi di ogni segmento (durata invariata)
    for i, s in enumerate(segmenti):
        args += ["-ss", f"{s['in']:.3f}", "-t", f"{s['out'] - s['in']:.3f}", "-i", src]
        d = s["out"] - s["in"]
        fc.append(f"[{i}:a]aresample=48000,pan=mono|c0=0.5*c0+0.5*c1,afade=t=in:d={fade:.3f},"
                  f"afade=t=out:st={max(0, d - fade):.3f}:d={fade:.3f}[a{i}]")
    n = len(segmenti)
    fc.append("".join(f"[a{i}]" for i in range(n)) + f"concat=n={n}:v=0:a=1[cat]")
    chain = "highpass=f=75"
    if cfg.get("pulizia", True):
        chain += ",afftdn=nr=10:nf=-40:tn=1,acompressor=threshold=-21dB:ratio=3:attack=8:release=160:makeup=2"
    ultimo = "cat"
    args_seg, fc_crudo = list(args), list(fc)  # solo segmenti + concat: serve a misurare il ritardo dei filtri
    rt = _room_tone(src, prj, cfg)
    if rt:  # tappeto continuo del rumore di fondo reale sotto tutto l'audio: nessun silenzio digitale ai tagli
        args += ["-stream_loop", "-1", "-i", rt]
        fc.append(f"[cat]{chain}[den]")
        fc.append(f"[{n}:a]aresample=48000,pan=mono|c0=c0,volume={float(cfg.get('room_tone_db', -3.0)):.1f}dB[rt]")
        fc.append("[den][rt]amix=inputs=2:duration=first:normalize=0:dropout_transition=0[mix]")
        fc.append("[mix]pan=stereo|c0=c0|c1=c0[pre]")
    else:
        fc.append(f"[cat]{chain},pan=stereo|c0=c0|c1=c0[pre]")
    grezzo = prj / "audio_montato.wav"
    script_a = prj / "filtro_audio.txt"  # su file: con molti segmenti la riga di comando supera il limite di Windows
    script_a.write_text(";\n".join(fc), encoding="utf-8")
    ffmpeg(args + filtro_da_file(script_a) + ["-map", "[pre]", "-c:a", "pcm_s16le", grezzo])
    lufs = cfg.get("lufs", -16)
    r = ffmpeg(["-i", grezzo, "-af", f"loudnorm=I={lufs}:TP=-2:LRA=11:print_format=json", "-f", "null", "-"],
               capture=True)
    js = json.loads(re.findall(r"\{[^{}]*\"input_i\"[^{}]*\}", r.stderr)[-1])
    ln = (f"loudnorm=I={lufs}:TP=-2:LRA=11:measured_I={js['input_i']}:measured_TP={js['input_tp']}:"
          f"measured_LRA={js['input_lra']}:measured_thresh={js['input_thresh']}:offset={js['target_offset']}:linear=true"
          ",alimiter=limit=0.79:attack=5:release=50:level=false")
    finale = prj / "audio_finale.wav"
    mus = piano.get("musica")
    if mus:
        mp = Path(mus["file"])
        mp = ROOT / mp if not mp.is_absolute() else mp
        ffmpeg(["-i", grezzo, "-stream_loop", "-1", "-i", mp, "-filter_complex",
                f"[0:a]{ln},aresample=48000,asplit=2[v][sc];"
                f"[1:a]aresample=48000,aformat=channel_layouts=stereo,volume={mus.get('db', -26)}dB,afade=t=in:d=2[m];"
                f"[m][sc]sidechaincompress=threshold=0.03:ratio=6:attack=20:release=400[md];"
                f"[v][md]amix=inputs=2:duration=first:normalize=0[o]",
                "-map", "[o]", "-c:a", "pcm_s16le", finale])
    else:
        ffmpeg(["-i", grezzo, "-af", f"{ln},aresample=48000", "-c:a", "pcm_s16le", finale])
    if cfg.get("compensa_latenza", True):
        _compensa_latenza(args_seg, fc_crudo, finale, sum(s_["out"] - s_["in"] for s_ in segmenti), prj)
    return finale


# ------------------------------------------------------------------ video

def filtro_hdr(src) -> str:
    """Se la sorgente è HDR (iPhone HLG o PQ), conversione in SDR BT.709 con tone mapping."""
    try:
        r = run([tool("ffprobe"), "-v", "error", "-select_streams", "v:0", "-show_entries",
                 "stream=color_transfer", "-of", "default=nw=1:nk=1", src], capture=True)
        trc = r.stdout.strip()
    except Exception:
        trc = ""
    if trc in ("arib-std-b67", "smpte2084"):
        return ("zscale=t=linear:npl=203,format=gbrpf32le,zscale=p=bt709,tonemap=mobius:desat=0,"
                "zscale=t=bt709:m=bt709:r=tv,format=yuv420p,")
    return ""


def unione(termini) -> str:
    """Somma di condizioni come albero bilanciato: il parser di ffmpeg non regge catene lunghe."""
    termini = list(termini)
    if not termini:
        return "0"
    while len(termini) > 1:
        termini = [f"({termini[i]}+{termini[i + 1]})" if i + 1 < len(termini) else termini[i]
                   for i in range(0, len(termini), 2)]
    return termini[0]


def crop_zoom(z: float, c) -> str:
    if not z or z <= 1.0001:
        return ""
    cx, cy = c
    return (f",crop=w=iw/{z}:h=ih/{z}:x='min(max({cx}*iw-ow/2,0),iw-ow)':y='min(max({cy}*ih-oh/2,0),ih-oh)'"
            f",scale={W}:{H}:flags=lanczos")


def zoom_automatici(segmenti, z: float):
    """Alterna lo zoom sui tagli 'veri' (salto > 0,7 s) per nascondere gli stacchi; i tagli di sola pausa restano uguali."""
    stato = False
    for i, s in enumerate(segmenti):
        if "zoom" in s:
            continue
        if i > 0 and s["in"] - segmenti[i - 1]["out"] > 0.7:
            stato = not stato
        s["zoom"] = z if (stato and z) else 1.0
    return segmenti


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("piano")
    ap.add_argument("--bozza", action="store_true")
    ap.add_argument("--solo-grafiche", action="store_true")
    a = ap.parse_args()
    t_inizio = time.time()

    pp = Path(a.piano)
    pp = ROOT / pp if not pp.is_absolute() else pp
    prj = pp.parent
    piano = load_json(pp)
    progetto = load_json(prj / "progetto.json") if (prj / "progetto.json").exists() else {}
    src = Path(piano.get("sorgente") or progetto["sorgente"])
    src = ROOT / src if not src.is_absolute() else src
    nome = progetto.get("nome", prj.name)
    out = Path(piano.get("uscita") or (DA_RIVEDERE / f"{nome}.mp4"))
    out = ROOT / out if not out.is_absolute() else out
    out.parent.mkdir(parents=True, exist_ok=True)
    gdir = prj / "grafiche"
    gdir.mkdir(exist_ok=True)

    segmenti = sorted(piano["segmenti"], key=lambda s: s["in"])
    for s_ in segmenti:  # tempi sulla griglia dei fotogrammi: audio e video restano allineati
        s_["in"] = round(round(s_["in"] * FPS) / FPS, 4)
        s_["out"] = round(round(s_["out"] * FPS) / FPS, 4)
    zoom_automatici(segmenti, piano.get("zoom_salti", 1.12))
    m = Mappa(segmenti)
    print(f"segmenti {len(segmenti)}, durata montata {fmt_t(m.durata)}", flush=True)

    # 1. grafiche
    grafiche = []
    for g in piano.get("grafiche", []):
        t0, t1 = m(g["da"]), m(g["a"], "indietro")
        if t1 - t0 < 0.5:
            print("grafica saltata (troppo corta dopo i tagli):", g.get("id"), flush=True)
            continue
        alpha = g.get("layout") == "overlay"
        props = converti_props(g.get("props", {}), m, t0)
        props["durata_s"] = round(t1 - t0, 3)
        props.setdefault("pip", g.get("layout") == "full_pip")
        if "file" in g:
            f = Path(g["file"])
            f = ROOT / f if not f.is_absolute() else f
        else:
            f = render_grafica(g["composizione"], props, gdir / g.get("id", "g"), alpha)
        grafiche.append({**g, "t0": t0, "t1": t1, "file_r": f, "alpha": alpha})
    if a.solo_grafiche:
        print("grafiche pronte:", [str(g["file_r"]) for g in grafiche])
        return

    # 2. audio
    audio = render_audio(src, segmenti, piano, prj)

    # 3. sottotitoli
    parole = load_json(prj / "parole.json") if (prj / "parole.json").exists() else []
    righe = righe_sottotitoli(parole, segmenti, m)
    ass, srt = prj / "sottotitoli.ass", out.with_suffix(".srt")
    scrivi_sottotitoli(righe, ass, prj / "sottotitoli_corpo.srt")
    off_intro = float(piano["intro"].get("props", {}).get("durata_s", 4)) if piano.get("intro") else 0.0
    scrivi_sottotitoli([(a_ + off_intro, b_ + off_intro, t_) for a_, b_, t_ in righe], prj / "_tmp.ass", srt)

    # 4. video: una sola decodifica della sorgente, i tagli con select (niente decine di decoder 4K aperti)
    args, fc = [], []
    hdr = filtro_hdr(src)
    print("HDR -> SDR:", bool(hdr), flush=True)
    sel = unione(f"between(t,{s['in'] - 0.001:.3f},{s['out'] - 0.002:.3f})" for s in segmenti)
    # prima si scelgono i fotogrammi tenuti, poi si scala e si converte: niente lavoro sulle parti tagliate
    args += ["-hwaccel", "auto", "-i", src]
    fc.append(f"[0:v]fps={FPS},select='{sel}',setpts=N/({FPS}*TB),"
              f"scale={W}:{H}:force_original_aspect_ratio=increase:flags=lanczos,crop={W}:{H},setsar=1,"
              f"{hdr}format=yuv420p[c0]")
    zs = [s for s in segmenti if s.get("zoom", 1.0) > 1.0001]
    if zs:
        z = zs[0]["zoom"]
        ce = zs[0].get("centro", [0.5, 0.42])
        en = unione(f"between(t,{m(s['in']):.3f},{m(s['out'], 'indietro') - 0.001:.3f})" for s in zs)
        fc.append(f"[c0]split=2[cA][cB];[cB]{crop_zoom(z, ce).lstrip(',')},setsar=1[cZ];"
                  f"[cA][cZ]overlay=enable='{en}'[cam]")
    else:
        fc.append("[c0]null[cam]")
    idx = 1

    # registrazione schermo sincronizzata (scene_schermo)
    sch = piano.get("schermo") or progetto.get("schermo")
    scene = [] if not sch else [dict(x, t0=m(x["da"]), t1=m(x["a"], "indietro")) for x in piano.get("scene_schermo", [])]
    scene = [x for x in scene if x["t1"] - x["t0"] >= 0.5]
    if scene:
        sf = Path(sch["file"])
        sf = ROOT / sf if not sf.is_absolute() else sf
        off = float(sch.get("offset_s", 0.0))  # t_iphone = t_schermo + off
        args += ["-i", sf]
        si = idx
        idx += 1
        fc.append(f"[{si}:v]setpts=PTS+({off:.3f})/TB,fps={FPS}:start_time=0,select='{sel}',setpts=N/({FPS}*TB),"
                  f"scale={W}:{H}:force_original_aspect_ratio=decrease:flags=lanczos,"
                  f"pad={W}:{H}:(ow-iw)/2:(oh-ih)/2:color=black,setsar=1,format=yuv420p[scr0]")
        zsc = [x for x in scene if x.get("zoom") and float(x["zoom"][0]) > 1.0001]
        cs = "scr0"
        for k, x in enumerate(zsc):
            zz, cx, cy = x["zoom"]
            fc.append(f"[{cs}]split=2[sa{k}][sb{k}];[sb{k}]{crop_zoom(float(zz), (cx, cy)).lstrip(',')},setsar=1[sz{k}];"
                      f"[sa{k}][sz{k}]overlay=enable='between(t,{x['t0']:.3f},{x['t1']:.3f})'[scr{k + 1}]")
            cs = f"scr{k + 1}"
        en = unione(f"between(t,{x['t0']:.3f},{x['t1']:.3f})" for x in scene)
        fc.append(f"[cam][{cs}]overlay=enable='{en}'[camS]")
        cam_lbl = "camS"
    else:
        cam_lbl = "cam"
    args += ["-i", audio]
    i_audio = idx
    idx += 1

    full = [g for g in grafiche if g["layout"] in ("full", "full_pip")]
    pip = [g for g in full if g["layout"] == "full_pip"]
    scene_pip = [x for x in scene if x.get("layout", "schermo_pip") == "schermo_pip"]
    cur = cam_lbl
    need_pip = bool(pip or scene_pip)
    split_line = "[cam]split=2[camB][pipsrc]" if need_pip else "[cam]null[camB]"
    if cam_lbl == "camS":
        pos = next(i for i, l in enumerate(fc) if l.startswith("[cam]["))
        fc[pos] = fc[pos].replace("[cam][", "[camB][", 1)
        fc.insert(pos, split_line)
        cur = "camS"
    else:
        fc.append(split_line)
        cur = "camB"
    if need_pip:
        args += ["-loop", "1", "-i", maschera_pip(prj / "maschera_pip.png")]
        i_mask = idx
        idx += 1
        fc.append(f"[pipsrc]scale={PIP_W}:{PIP_H},format=yuva420p[pp0];[{i_mask}:v]format=gray,"
                  f"scale={PIP_W}:{PIP_H}[mk];[pp0][mk]alphamerge[pip]")
    for k, g in enumerate(grafiche):
        args += ["-i", g["file_r"]]
        gi = idx
        idx += 1
        d = g["t1"] - g["t0"]
        fade = (f",fade=t=in:st=0:d={FADE}:alpha=1,fade=t=out:st={max(0, d - FADE):.3f}:d={FADE}:alpha=1"
                if g["layout"] != "overlay" or g.get("dissolvenza", True) else "")
        fc.append(f"[{gi}:v]fps={FPS},scale={W}:{H},format=yuva420p,trim=duration={d:.3f}{fade},"
                  f"setpts=PTS-STARTPTS+{g['t0']:.3f}/TB[g{k}]")
        fc.append(f"[{cur}][g{k}]overlay=eof_action=pass:enable='between(t,{g['t0']:.3f},{g['t1']:.3f})'[o{k}]")
        cur = f"o{k}"
    if need_pip:
        # un riquadro per ogni grafica full_pip e ogni scena schermo_pip, con dissolvenza
        iv = [(g["t0"], g["t1"]) for g in pip] + [(x["t0"], x["t1"]) for x in scene_pip]
        np_ = len(iv)
        fc.append(f"[pip]split={np_}" + "".join(f"[pq{k}]" for k in range(np_)) if np_ > 1 else "[pip]null[pq0]")
        for k, (t0_, t1_) in enumerate(iv):
            fc.append(f"[pq{k}]fade=t=in:st={t0_:.3f}:d={FADE}:alpha=1,"
                      f"fade=t=out:st={t1_ - FADE:.3f}:d={FADE}:alpha=1[pf{k}]")
            fc.append(f"[{cur}][pf{k}]overlay=x={W - PIP_W - PIP_M}:y={H - PIP_H - PIP_M}:"
                      f"enable='between(t,{t0_:.3f},{t1_:.3f})'[op{k}]")
            cur = f"op{k}"
    if piano.get("sottotitoli", {}).get("impressi", False):
        fonts = ASSETS / "font"
        fc.append(f"[{cur}]subtitles='{ff_path(ass)}':fontsdir='{ff_path(fonts)}'[sub]")
        cur = "sub"
    fc.append(f"[{cur}]format=yuv420p[vout]")
    script = prj / "filtro.txt"
    script.write_text(";\n".join(fc), encoding="utf-8")
    corpo = prj / "corpo.mp4" if (piano.get("intro") or piano.get("outro")) else out
    ffmpeg(args + filtro_da_file(script) + [ "-map", "[vout]", "-map", f"{i_audio}:a",
                   "-r", str(FPS)] +
           (video_encoder("bozza" if a.bozza else "alta") if corpo == out or a.bozza else
            ["-c:v", "h264_nvenc", "-preset", "p4", "-tune", "lossless", "-pix_fmt", "yuv420p"]) +
           ["-c:a", "pcm_s16le" if corpo != out else "aac", "-t", f"{m.durata:.3f}",
            corpo.with_suffix(".mkv") if corpo != out else corpo])
    if corpo != out:
        corpo = corpo.with_suffix(".mkv")

    # 5. sigla e chiusura
    if corpo != out:
        parti = []
        for chiave in ("intro", None, "outro"):
            if chiave is None:
                parti.append(corpo)
                continue
            c = piano.get(chiave)
            if c:
                props = dict(c.get("props", {}))
                props.setdefault("durata_s", c.get("durata_s", 4))
                parti.append(render_grafica(c["composizione"], props, gdir / chiave, False))
        args, fc = [], []
        for i, p in enumerate(parti):
            args += ["-i", p]
            has_a = probe(p)["audio"] is not None
            fc.append(f"[{i}:v]fps={FPS},scale={W}:{H},setsar=1,format=yuv420p[v{i}]")
            if has_a:
                fc.append(f"[{i}:a]aresample=48000,aformat=channel_layouts=stereo[a{i}]")
            else:
                d = probe(p)["durata"]
                fc.append(f"anullsrc=r=48000:cl=stereo,atrim=duration={d:.3f}[a{i}]")
        fc.append("".join(f"[v{i}][a{i}]" for i in range(len(parti))) + f"concat=n={len(parti)}:v=1:a=1[v][a]")
        ffmpeg(args + ["-filter_complex", ";".join(fc), "-map", "[v]", "-map", "[a]"] +
               video_encoder("bozza" if a.bozza else "alta") + ["-c:a", "aac", "-b:a", "192k",
                                                                 "-movflags", "+faststart", out])

    off = 0.0
    if piano.get("intro"):
        c = piano["intro"]
        off = float(c.get("props", {}).get("durata_s", c.get("durata_s", 4)))
    tagli = [round(c + off, 3) for c in m.tagli()]
    save_json(prj / "render.json", {"uscita": str(out), "srt": str(srt), "durata": m.durata, "offset_corpo": off, "tagli": tagli,
                                     "segmenti": segmenti, "grafiche": [{k: (str(v) if isinstance(v, Path) else v)
                                                                         for k, v in g.items()} for g in grafiche],
                                     "secondi_render": round(time.time() - t_inizio, 1)})
    print(f"OK {out} ({fmt_t(m.durata)}) in {time.time() - t_inizio:.0f}s", flush=True)


if __name__ == "__main__":
    main()
