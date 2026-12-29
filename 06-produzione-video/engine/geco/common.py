"""Utilità condivise del motore di montaggio GE.CO."""
from __future__ import annotations

import json
import os
import re
import shutil
import subprocess
import sys
from pathlib import Path

for _s in (sys.stdout, sys.stderr):
    try:
        _s.reconfigure(encoding="utf-8", errors="replace")
    except Exception:
        pass

ENGINE = Path(__file__).resolve().parent.parent
ROOT = ENGINE.parent
MOTION = ROOT / "motion"
ASSETS = ROOT / "assets"
DA_MONTARE = ROOT / "1_da_montare"
LAVORAZIONE = ROOT / "2_in_lavorazione"
DA_RIVEDERE = ROOT / "3_da_rivedere"
PRONTI = ROOT / "4_pronti"
IS_WIN = os.name == "nt"
NO_WINDOW = 0x08000000 if IS_WIN else 0


def tool(name: str) -> str:
    exe = shutil.which(name)
    if exe:
        return exe
    if IS_WIN:
        c = Path(os.environ.get("LOCALAPPDATA", "")) / "Microsoft" / "WinGet" / "Links" / f"{name}.exe"
        if c.exists():
            return str(c)
    raise RuntimeError(f"{name} non trovato")


def run(cmd: list, cwd: Path | None = None, capture: bool = False, check: bool = True) -> subprocess.CompletedProcess:
    cmd = [str(c) for c in cmd]
    print("$", subprocess.list2cmdline(cmd)[:600], flush=True)
    r = subprocess.run(cmd, cwd=str(cwd) if cwd else None, stdin=subprocess.DEVNULL,
                       capture_output=capture, text=True, encoding="utf-8", errors="replace",
                       creationflags=NO_WINDOW)
    if check and r.returncode != 0:
        if capture:
            print(r.stdout[-3000:], r.stderr[-6000:], file=sys.stderr)
        raise RuntimeError(f"comando fallito ({r.returncode}): {cmd[0]}")
    return r


def ffmpeg(args: list, capture: bool = False, check: bool = True) -> subprocess.CompletedProcess:
    return run([tool("ffmpeg"), "-hide_banner", "-nostdin", "-y"] + list(args), cwd=ROOT, capture=capture, check=check)


_MAJOR = None


def ffmpeg_major() -> int:
    global _MAJOR
    if _MAJOR is None:
        r = run([tool("ffmpeg"), "-version"], capture=True)
        m = re.search(r"ffmpeg version n?(\d+)", r.stdout)
        _MAJOR = int(m.group(1)) if m else 7
    return _MAJOR


def filtro_da_file(path: Path) -> list:
    """Argomenti per leggere un filter_complex da file (sintassi diversa da ffmpeg 7 in poi)."""
    return ["-/filter_complex", path] if ffmpeg_major() >= 7 else ["-filter_complex_script", path]


def probe(path: Path) -> dict:
    r = run([tool("ffprobe"), "-v", "error", "-print_format", "json", "-show_format", "-show_streams", path],
            capture=True)
    d = json.loads(r.stdout)
    v = next((s for s in d["streams"] if s["codec_type"] == "video"), None)
    a = next((s for s in d["streams"] if s["codec_type"] == "audio"), None)
    info = {"durata": float(d["format"]["duration"]), "video": None, "audio": None}
    if v:
        num, den = (v.get("avg_frame_rate") or v.get("r_frame_rate") or "30/1").split("/")
        rot = 0
        for sd in v.get("side_data_list", []) or []:
            if "rotation" in sd:
                rot = int(sd["rotation"])
        rot = rot or int((v.get("tags") or {}).get("rotate", 0))
        w, h = int(v["width"]), int(v["height"])
        if abs(rot) in (90, 270):
            w, h = h, w
        info["video"] = {"w": w, "h": h, "fps": round(float(num) / float(den or 1), 3), "rotazione": rot,
                         "codec": v["codec_name"]}
    if a:
        info["audio"] = {"sr": int(a["sample_rate"]), "canali": int(a.get("channels", 1)), "codec": a["codec_name"]}
    return info


_NVENC = None


def has_nvenc() -> bool:
    global _NVENC
    if _NVENC is None:
        try:
            r = run([tool("ffmpeg"), "-hide_banner", "-f", "lavfi", "-i", "color=c=black:s=256x144:d=0.2",
                     "-c:v", "h264_nvenc", "-f", "null", "-"], capture=True, check=False)
            _NVENC = r.returncode == 0
        except Exception:
            _NVENC = False
    return _NVENC


def video_encoder(qualita: str = "alta") -> list:
    """Parametri di codifica: NVENC sulla GPU se c'è, altrimenti x264."""
    if has_nvenc():
        cq = {"alta": "15", "bozza": "26"}[qualita]
        return ["-c:v", "h264_nvenc", "-preset", "p7", "-tune", "hq", "-rc", "vbr", "-cq", cq, "-b:v", "0",
                "-maxrate", "40M", "-bufsize", "80M", "-spatial-aq", "1", "-aq-strength", "8",
                "-rc-lookahead", "32", "-bf", "3", "-profile:v", "high", "-pix_fmt", "yuv420p",
                "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709"]
    crf = {"alta": "19", "bozza": "26"}[qualita]
    return ["-c:v", "libx264", "-preset", "veryfast" if qualita == "bozza" else "medium", "-crf", crf,
            "-pix_fmt", "yuv420p"]


def save_json(path: Path, data) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")


def load_json(path: Path):
    return json.loads(Path(path).read_text(encoding="utf-8"))


def ff_path(p: Path) -> str:
    """Percorso per i filtri ffmpeg (subtitles=...): relativo alla radice, senza lettera di unità."""
    p = Path(p).resolve()
    try:
        p = p.relative_to(ROOT)
    except ValueError:
        pass
    return str(p).replace("\\", "/")


def fmt_t(t: float) -> str:
    m, s = divmod(max(0.0, t), 60)
    return f"{int(m)}:{s:05.2f}"
