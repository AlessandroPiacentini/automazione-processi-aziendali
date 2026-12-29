"""Video brevi verticali 9:16, v2: ffmpeg per i tagli + Remotion (composizione `Verticale`) per tutta la grafica.

Uso:  python engine/verticale2.py 2_in_lavorazione/NOME/verticale2.json [--bozza] [--solo-camera] [--solo-props]

Fasi:
  (a) ffmpeg: taglia e concatena i segmenti dal MOV iPhone (rotazione, HEVC, HDR HLG -> SDR), audio pulito
      e normalizzato -14 LUFS / -1 dBTP  ->  motion/public/v2/NOME/camera_montata.mp4 (1080x1920, 30 fps)
  (b) rimappa i tempi di parole.json (tempi sorgente) sul video montato, copia immagini/clip in motion/public
  (c) npx remotion render src/index.ts Verticale ... --props=props_v2.json (muto), poi rimette l'audio della
      camera con ffmpeg (copia, nessuna ricodifica: il -14 LUFS resta esatto)

Schema del piano e esempio: wiki/motore/verticale2.md
"""
from __future__ import annotations

import argparse
import subprocess
import json
import os
import re
import shutil
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from geco.common import (  # noqa: E402
    DA_RIVEDERE, MOTION, ROOT, ffmpeg, filtro_da_file, fmt_t, load_json, probe, run, save_json, tool, video_encoder,
)

try:  # stesso motore di render.py/verticale.py quando c'è (sul PC); nel dubbio si usano i ripieghi qui sotto
    import render as R  # noqa: E402
except Exception:  # pragma: no cover
    R = None

VW, VH, FPS = 1080, 1920, 30


# ------------------------------------------------------------------ tempi
class Mappa:
    """Tempo del file sorgente -> tempo del video montato (segmenti ordinati, senza sovrapposizioni)."""

    def __init__(self, segmenti):
        self.seg = segmenti
        self.off = []
        acc = 0.0
        for s in segmenti:
            self.off.append(acc)
            acc += s["out"] - s["in"]
        self.durata = acc

    def __call__(self, t: float, verso: str = "avanti") -> float:
        for s, o in zip(self.seg, self.off):
            if s["in"] <= t <= s["out"]:
                return round(o + t - s["in"], 3)
        # t cade in un taglio: aggancia all'inizio del segmento dopo ("avanti") o alla fine di quello prima
        if verso == "indietro":
            prima = [(s, o) for s, o in zip(self.seg, self.off) if s["out"] < t]
            return round(prima[-1][1] + prima[-1][0]["out"] - prima[-1][0]["in"], 3) if prima else 0.0
        dopo = [o for s, o in zip(self.seg, self.off) if s["in"] > t]
        return round(dopo[0], 3) if dopo else round(self.durata, 3)

    def tagli(self):
        return [round(o, 3) for o in self.off[1:]]


def unione(espr):
    return "+".join(espr) or "0"


def selezione(segmenti) -> str:
    # stessa selezione di verticale.py (fps -> select -> setpts) così video e audio restano allineati
    return unione(f"between(t,{s['in'] - 0.001:.3f},{s['out'] - 0.002:.3f})" for s in segmenti)


# ------------------------------------------------------------------ (a) camera montata
def _filtro_hdr(src: Path) -> str:
    if R is not None and hasattr(R, "filtro_hdr"):
        return R.filtro_hdr(src)
    # ripiego: stessa idea di render.py (HLG/PQ dell'iPhone -> SDR bt709 con zscale + tonemap)
    r = run([tool("ffprobe"), "-v", "error", "-select_streams", "v:0", "-show_entries",
             "stream=color_transfer,color_primaries", "-of", "json", src], capture=True)
    st = (json.loads(r.stdout).get("streams") or [{}])[0]
    if st.get("color_transfer") in ("arib-std-b67", "smpte2084") or st.get("color_primaries") == "bt2020":
        return ("zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap=hable:desat=0,"
                "zscale=t=bt709:m=bt709:r=tv,")
    return ""


def _audio_ripiego(src: Path, segmenti, piano, prj: Path) -> Path:
    """Audio montato: stessa selezione del video, pulizia leggera, loudnorm a due passate (-14 LUFS, -1 dBTP)."""
    cfg = piano.get("audio", {})
    lufs = float(cfg.get("lufs", -14))
    tp = float(cfg.get("tp", -1.0))
    sel = selezione(segmenti)
    base = f"aselect='{sel}',asetpts=N/SR/TB,aresample=48000"
    if cfg.get("pulizia", True):
        base += ",highpass=f=70,afftdn=nf=-28:tn=1,lowpass=f=16000"
    script = prj / "_v2_audio1.txt"
    script.write_text(f"[0:a]{base},loudnorm=I={lufs}:TP={tp}:LRA=11:print_format=json[a]", encoding="utf-8")
    r = ffmpeg(["-i", src] + filtro_da_file(script) + ["-map", "[a]", "-f", "null", "-"], capture=True)
    m = json.loads(re.findall(r"\{[^{}]*\"input_i\"[^{}]*\}", r.stderr)[-1])
    ln = (f"loudnorm=I={lufs}:TP={tp}:LRA=11:measured_I={m['input_i']}:measured_TP={m['input_tp']}:"
          f"measured_LRA={m['input_lra']}:measured_thresh={m['input_thresh']}:offset={m['target_offset']}:linear=true")
    script.write_text(f"[0:a]{base},{ln},aresample=48000[a]", encoding="utf-8")
    out = prj / "_v2_audio.wav"
    ffmpeg(["-i", src] + filtro_da_file(script) + ["-map", "[a]", "-c:a", "pcm_s16le", out])
    return out


def _scala_camera(piano) -> str:
    """camera_zoom < 1 (sorgenti orizzontali, es. lezioni 16:9): volto più piccolo. La sorgente va alta VH*zoom,
    si ritaglia larga VW al centro e si riempie sotto fino a VH (la finestra split deve stare nella parte utile)."""
    z = float(piano.get("camera_zoom", 1) or 1)
    if z >= 1:
        return f"scale={VW}:{VH}:force_original_aspect_ratio=increase:flags=lanczos,crop={VW}:{VH},setsar=1,"
    h = int(round(VH * z / 2) * 2)
    cx = float(piano.get("camera_x", 0.5))  # 0 = bordo sinistro, 0.5 = centro, 1 = bordo destro della sorgente
    return (f"scale={VW}:{h}:force_original_aspect_ratio=increase:flags=lanczos,crop={VW}:{h}:(iw-{VW})*{cx}:0,"
            f"pad={VW}:{VH}:0:0:black,setsar=1,")


def camera_montata(src: Path, segmenti, piano, prj: Path, uscita: Path, durata: float, bozza: bool) -> None:
    if R is not None and hasattr(R, "render_audio"):
        audio = Path(R.render_audio(src, segmenti, piano, prj))
    else:
        audio = _audio_ripiego(src, segmenti, piano, prj)
    sel = selezione(segmenti)
    hdr = _filtro_hdr(src)
    # ffmpeg applica da solo la rotazione del MOV (autorotate): qui arriva già verticale
    fc = (f"[0:v]fps={FPS},select='{sel}',setpts=N/({FPS}*TB),"
          + _scala_camera(piano) +
          f"{hdr}format=yuv420p[v]")
    script = prj / "_v2_filtro.txt"
    script.write_text(fc, encoding="utf-8")
    uscita.parent.mkdir(parents=True, exist_ok=True)
    ffmpeg(["-i", src, "-i", audio] + filtro_da_file(script)
           + ["-map", "[v]", "-map", "1:a", "-r", str(FPS)] + video_encoder("bozza" if bozza else "alta")
           + ["-g", str(FPS), "-c:a", "aac", "-b:a", "192k", "-ar", "48000", "-t", f"{durata:.3f}",
              "-movflags", "+faststart", uscita])


def misura_loudness(f: Path) -> str:
    r = ffmpeg(["-i", f, "-af", "ebur128=peak=true", "-f", "null", "-"], capture=True, check=False)
    i = re.findall(r"I:\s+(-?[\d.]+) LUFS", r.stderr)
    p = re.findall(r"Peak:\s+(-?[\d.]+) dBFS", r.stderr)
    return f"{i[-1] if i else '?'} LUFS, true peak {p[-1] if p else '?'} dBTP"


# ------------------------------------------------------------------ (b) parole e props
def _norm(x: str) -> str:
    return x.lower().strip(".,?!;:")


def parole_montate(parole, segmenti, m: Mappa, nascondi=(), correzioni=None):
    """Stessa logica di verticale.gruppi(): tiene le parole dentro i segmenti, rimappa i tempi, applica le correzioni."""
    kept = []
    for w in parole:
        a0, b0 = max(w["s"], w["e"] - 0.35), w["e"]  # whisper allunga le parole sulle pause
        if any(min(b0, s["out"]) - max(a0, s["in"]) > min(0.08, 0.5 * (b0 - a0)) for s in segmenti):
            s_ = m(max(w["s"], a0))
            e_ = max(s_ + 0.05, m(w["e"], "indietro"))
            kept.append({"w": w["w"].strip(), "s": s_, "e": round(e_, 3)})
    for chiave, sost in sorted((correzioni or {}).items(), key=lambda kv: -len(kv[0].split())):
        toks = chiave.split()
        i = 0
        while i <= len(kept) - len(toks):
            if [_norm(x["w"]) for x in kept[i:i + len(toks)]] == [_norm(t) for t in toks]:
                coda = kept[i + len(toks) - 1]["w"]
                punt = coda[len(coda.rstrip(".,?!;:")):]
                kept[i:i + len(toks)] = [{"w": sost + punt, "s": kept[i]["s"], "e": kept[i + len(toks) - 1]["e"]}]
            i += 1
    nasc = {_norm(p) for p in nascondi}
    return [w for w in kept if w["w"] and _norm(w["w"]) not in nasc]


def _risolvi(p: str | Path, prj: Path) -> Path:
    p = Path(str(p).replace("\\", "/")) if not re.match(r"^[A-Za-z]:[\\/]", str(p)) else Path(p)
    if p.is_absolute():
        return p
    for base in (prj, ROOT):
        if (base / p).exists():
            return base / p
    return ROOT / p


def pubblica(f: str, prj: Path, pub: Path, nome: str) -> str:
    """Copia un file in motion/public/v2/NOME/ e restituisce il percorso per staticFile()."""
    if re.match(r"^(https?:|data:)", f):
        return f
    srcf = _risolvi(f, prj)
    if not srcf.exists():
        raise FileNotFoundError(f"file non trovato: {srcf}")
    dst = pub / srcf.name
    if not dst.exists() or dst.stat().st_mtime < srcf.stat().st_mtime or dst.stat().st_size != srcf.stat().st_size:
        try:
            if dst.exists():
                dst.unlink()
            os.link(srcf, dst)  # stesso disco: nessuna copia
        except OSError:
            shutil.copy2(srcf, dst)
    return f"v2/{nome}/{srcf.name}"


def _tempi_relativi(x, da, T):
    """Converte ogni chiave "<nome>_src" (secondi del MOV) in "<nome>" relativo all'inizio della scheda nel montato.
    Così le comparse (punti, dopo_da...) restano sincronizzate anche se i tagli cambiano."""
    if isinstance(x, list):
        for y in x:
            _tempi_relativi(y, da, T)
    elif isinstance(x, dict):
        for k in [k for k in x if k.endswith("_src") and isinstance(x[k], (int, float))]:
            x[k[:-4]] = round(max(0.0, T(x.pop(k)) - da), 3)
        for v in x.values():
            _tempi_relativi(v, da, T)


def costruisci_props(piano, prj: Path, m: Mappa, segmenti, pub: Path, nome: str) -> dict:
    sorg = bool(piano.get("tempi_sorgente"))  # true: da/a di sopra/punch/cta/capitoli sono in secondi del MOV
    T = (lambda t, v="avanti": m(float(t), v)) if sorg else (lambda t, v="avanti": round(float(t), 3))

    if piano.get("parole") is not None:  # già in tempi del montato (scritte a mano)
        parole = piano["parole"]
    else:
        parole = load_json(prj / "parole.json")
        for r in piano.get("ritocchi_parole", []):  # [{"vicino": 64.5, "s": 64.12, "e": 64.42}]
            w = min(parole, key=lambda w: abs(w["s"] - r["vicino"]))
            w["s"], w["e"] = r["s"], r["e"]
        parole = parole_montate(parole, segmenti, m, piano.get("parole_da_nascondere", []), piano.get("correzioni", {}))

    sopra = []
    for s in piano.get("sopra", []):
        s = json.loads(json.dumps(s))
        s["da"], s["a"] = T(s["da"]), T(s["a"], "indietro")
        p = s.setdefault("props", {})
        _tempi_relativi(p, s["da"], T)  # *_src (tempi del MOV) -> secondi dall'inizio della scheda
        if s["tipo"] in ("immagine", "clip") and p.get("file"):
            f = _risolvi(p["file"], prj)
            if s["tipo"] == "clip" and not (p.get("w") and p.get("h")):
                info = probe(f)["video"]
                p["w"], p["h"] = info["w"], info["h"]
            p["file"] = pubblica(p["file"], prj, pub, nome)
        sopra.append(s)
    sopra.sort(key=lambda s: s["da"])
    for a, b in zip(sopra, sopra[1:]):  # buchi corti tra due schede (tagli tra blocchi): la prima resta fino alla seconda
        if 0 < b["da"] - a["a"] < 0.6:
            a["a"] = b["da"]
    for a, b in zip(sopra, sopra[1:]):
        if b["da"] - a["a"] > 0.05:
            print(f"! buco nella metà alta {fmt_t(a['a'])}–{fmt_t(b['da'])}: resta lo sfondo", flush=True)
        if a["a"] - a["da"] > 4.0:
            print(f"! scheda ferma {a['a'] - a['da']:.1f} s a {fmt_t(a['da'])} (standard: cambio ogni 2–4 s)", flush=True)

    props = {
        "durata_s": round(m.durata, 3),
        "camera": f"v2/{nome}/camera_montata.mp4",
        "layout": piano.get("layout", "split"),
        "parole": parole,
        "sopra": sopra,
        "muto": True,
    }
    for k in ("crop_y", "volto_y", "evidenzia", "colore_evidenzia", "stile_sottotitoli"):
        if k in piano:
            props[k] = piano[k]
    if piano.get("titolo"):
        t = dict(piano["titolo"])
        t["a_s"] = round(float(t.get("a_s", t.get("a", 2.5))), 3)  # sempre in tempi del montato (parte da 0)
        props["titolo"] = t
    if piano.get("punch"):
        props["punch"] = [{**p, "da": T(p["da"]), "a": T(p["a"], "indietro")} for p in piano["punch"]]
    if piano.get("cta"):
        c = dict(piano["cta"])
        c["da"] = T(c["da"]) if "da" in c else round(m.durata - 2.5, 3)
        props["cta"] = c
    cc = piano.get("contatore_capitolo")
    if cc:
        props["contatore_capitolo"] = cc if isinstance(cc, str) else [{**x, "da": T(x["da"])} for x in cc]
    return props


# ------------------------------------------------------------------ (c) Remotion
def remotion(props_file: Path, uscita_video: Path, piano, bozza: bool) -> None:
    rc = piano.get("remotion", {})
    cmd = [tool("npx"), "remotion", "render", "src/index.ts", "Verticale", uscita_video,
           f"--props={props_file}", "--codec=h264", f"--crf={rc.get('crf', 24 if bozza else 16)}",
           "--muted", "--color-space=bt709", "--log=warn"]
    if rc.get("concurrency"):
        cmd.append(f"--concurrency={rc['concurrency']}")
    browser = rc.get("browser") or os.environ.get("REMOTION_BROWSER")
    if browser:
        cmd.append(f"--browser-executable={browser}")
    if bozza:
        cmd.append("--scale=0.5")
    run(cmd, cwd=MOTION)



def _n_fotogrammi(f) -> int:
    r = subprocess.run([tool("ffprobe"), "-v", "error", "-count_packets", "-select_streams", "v:0",
                        "-show_entries", "stream=nb_read_packets", "-of", "csv=p=0", str(f)],
                       capture_output=True, text=True)
    return int(r.stdout.strip().splitlines()[0])


def _verifica_fotogrammi(out: Path, cam: Path, durata: float) -> None:
    """Il finale deve avere tanti fotogrammi quanti la camera montata (= audio).
    Remotion a volte ne produce 2-4 in meno: si allunga clonando l'ultimo e si rimette l'audio."""
    attesi = round(durata * FPS)
    n = _n_fotogrammi(out)
    if n == attesi:
        print(f"fotogrammi OK ({n})", flush=True)
        return
    print(f"! fotogrammi {n} invece di {attesi}: correggo", flush=True)
    fix = out.with_name(out.stem + "_fix.mp4")
    manca = max(0, attesi - n)
    solo_v = out.with_name(out.stem + "_fixv.mp4")
    # due passaggi: con -frames:v nello stesso comando ffmpeg tronca l'audio
    ffmpeg(["-i", out, "-an", "-vf", f"tpad=stop_mode=clone:stop={manca}",
            "-c:v", "libx264", "-crf", "16", "-preset", "medium", "-pix_fmt", "yuv420p",
            "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709", solo_v])
    ffmpeg(["-i", solo_v, "-i", cam, "-map", "0:v", "-map", "1:a", "-c", "copy",
            "-movflags", "+faststart", fix])
    solo_v.unlink(missing_ok=True)
    n2 = _n_fotogrammi(fix)
    if n2 != attesi:
        raise SystemExit(f"fotogrammi ancora sbagliati: {n2} invece di {attesi}")
    fix.replace(out)
    print(f"fotogrammi corretti: {n2}", flush=True)

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("piano")
    ap.add_argument("--bozza", action="store_true", help="codifica veloce e Remotion a metà risoluzione")
    ap.add_argument("--solo-props", action="store_true", help="riusa la camera montata, rifà solo props e Remotion")
    ap.add_argument("--solo-camera", action="store_true", help="fa solo la fase (a)")
    a = ap.parse_args()
    t0 = time.time()
    pp = _risolvi(a.piano, ROOT)
    prj = pp.parent
    piano = load_json(pp)
    progetto = load_json(prj / "progetto.json") if (prj / "progetto.json").exists() else {}
    nome = re.sub(r"[^\w.-]+", "_", prj.name)
    out = _risolvi(piano.get("uscita") or (DA_RIVEDERE / f"{prj.name}.mp4"), ROOT)
    out.parent.mkdir(parents=True, exist_ok=True)
    pub = MOTION / "public" / "v2" / nome
    pub.mkdir(parents=True, exist_ok=True)
    cam = pub / "camera_montata.mp4"

    segmenti = sorted(piano["segmenti"], key=lambda s: s["in"])
    for s in segmenti:
        s["in"] = round(round(s["in"] * FPS) / FPS, 4)
        s["out"] = round(round(s["out"] * FPS) / FPS, 4)
    m = Mappa(segmenti)
    print(f"segmenti {len(segmenti)}, durata {fmt_t(m.durata)}", flush=True)
    if not 30 <= m.durata <= 75:
        print(f"! durata {m.durata:.1f} s fuori dallo standard 30–75 s", flush=True)

    if not (a.solo_props and cam.exists()):
        src = _risolvi(piano.get("sorgente") or progetto["sorgente"], ROOT)
        camera_montata(src, segmenti, piano, prj, cam, m.durata, a.bozza)
        print(f"camera montata: {cam} — {misura_loudness(cam)}", flush=True)
    if a.solo_camera:
        return

    props = costruisci_props(piano, prj, m, segmenti, pub, nome)
    props_file = prj / "props_v2.json"
    save_json(props_file, props)

    tmp = out.with_name(out.stem + "_remotion.mp4")
    remotion(props_file, tmp, piano, a.bozza)
    # audio della camera rimesso senza ricodifica (Remotion renderizza muto)
    ffmpeg(["-i", tmp, "-i", cam, "-map", "0:v", "-map", "1:a", "-c:v", "copy", "-c:a", "copy",
            "-movflags", "+faststart", out])
    tmp.unlink(missing_ok=True)
    _verifica_fotogrammi(out, cam, m.durata)

    # controllo rapido: 3 fotogrammi (0,1 s, metà, CTA) da guardare prima della consegna
    qc = prj / "qc_v2"
    qc.mkdir(exist_ok=True)
    for k, t in enumerate([0.1, m.durata / 2, max(0.1, m.durata - 1.2)]):
        ffmpeg(["-ss", f"{t:.2f}", "-i", out, "-frames:v", "1", "-q:v", "3", qc / f"f{k}_{t:05.1f}.jpg"], capture=True)
    save_json(prj / "render_v2.json", {"uscita": str(out), "segmenti": segmenti, "tagli": m.tagli(), "props": str(props_file)})
    print(f"OK {out} ({fmt_t(m.durata)}) — {misura_loudness(out)} — in {time.time() - t0:.0f}s", flush=True)


if __name__ == "__main__":
    main()
