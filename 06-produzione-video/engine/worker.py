"""Worker dei job: legge jobs\\queue ogni 2 secondi ed esegue un job alla volta.

Tipi ammessi (nessun comando shell libero, mai shell=True):
  transcribe, ffmpeg, remotion, python
Ogni percorso di input/output deve stare dentro ROOT, altrimenti il job fallisce.
"""
import json
import logging
import logging.handlers
import msvcrt
import os
import re
import shutil
import subprocess
import sys
import time
import traceback
from datetime import datetime
from pathlib import Path
from typing import Annotated, List, Literal, Optional, Union

from pydantic import BaseModel, ConfigDict, Field, TypeAdapter

ROOT = Path(__file__).resolve().parents[1]
QUEUE = ROOT / "jobs" / "queue"
RUNNING = ROOT / "jobs" / "running"
DONE = ROOT / "jobs" / "done"
FAILED = ROOT / "jobs" / "failed"
LOGS = ROOT / "logs"
ENGINE = ROOT / "engine"
MOTION = ROOT / "motion"
VENV_PYTHON = ROOT / ".venv" / "Scripts" / "python.exe"
REMOTION_CLI = MOTION / "node_modules" / "@remotion" / "cli" / "remotion-cli.js"

POLL_SECONDS = 2
DEFAULT_TIMEOUT = 6 * 3600
MAX_TIMEOUT = 24 * 3600
NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)

WHISPER_MODELS = {"tiny", "base", "small", "medium", "large-v3"}
DENIED_FFMPEG_OPTS = {"-safe", "-protocol_whitelist", "-protocol_blacklist"}
DENIED_FFMPEG_FORMATS = {"gdigrab", "dshow", "vfwcap", "x11grab", "openal", "decklink"}

log = logging.getLogger("worker")


class JobError(Exception):
    pass


# ---------------------------------------------------------------- sicurezza percorsi

def inside_root(p: Path) -> bool:
    try:
        return p.resolve().is_relative_to(ROOT)
    except (OSError, ValueError):
        return False


def check_path(value: str, what: str = "percorso") -> Path:
    """Risolve un percorso (relativo = relativo a ROOT) e verifica che stia in ROOT."""
    if not isinstance(value, str) or not value or "\x00" in value:
        raise JobError(f"{what}: valore non valido")
    p = Path(value)
    if not p.is_absolute():
        p = ROOT / p
    if not inside_root(p):
        raise JobError(f"{what} fuori da {ROOT}: {value}")
    return p.resolve()


_TRAVERSAL = re.compile(r"(^|[\\/])\.\.([\\/]|$)")
_DRIVE = re.compile(r"(?<![A-Za-z0-9])[A-Za-z]\\*:[\\/]")
_PROTOCOL = re.compile(r"^[A-Za-z][A-Za-z0-9+.\-]+:")
_FILTER_END = re.compile(r"""['",;\[\]]""")


def check_arg_text(a: str, what: str = "argomento") -> None:
    """Rifiuta in un argomento qualsiasi percorso che esca da ROOT (anche dentro stringhe di filtro)."""
    if not isinstance(a, str) or "\x00" in a or len(a) > 8192:
        raise JobError(f"{what} non valido")
    if _TRAVERSAL.search(a):
        raise JobError(f"{what} contiene '..': {a[:120]}")
    if a.startswith("\\\\") or a.startswith("//"):
        raise JobError(f"{what} UNC/rete non ammesso: {a[:120]}")
    if not a.startswith("-") and _PROTOCOL.match(a) and not _DRIVE.match(a):
        raise JobError(f"{what} con protocollo non ammesso: {a[:120]}")
    if a[:1] in ("/", "\\"):
        check_path(a, what)
    plain = bool(_DRIVE.match(a)) and "=" not in a
    for m in _DRIVE.finditer(a):
        rest = a[m.start():]
        if not plain:
            e = _FILTER_END.search(rest)
            if e:
                rest = rest[: e.start()]
        rest = re.sub(r"\\*:", ":", rest, count=1)
        check_path(rest, what)


def validate_ffmpeg_args(args: List[str]) -> None:
    for i, a in enumerate(args):
        prev = args[i - 1] if i else ""
        if a == "-":
            if prev != "null":
                raise JobError("stdin/stdout ('-') non ammessi")
            continue
        if a.upper() == "NUL" and prev == "null":
            continue
        if a in DENIED_FFMPEG_OPTS:
            raise JobError(f"opzione ffmpeg non ammessa: {a}")
        if prev == "-f" and a.lower() in DENIED_FFMPEG_FORMATS:
            raise JobError(f"formato/dispositivo non ammesso: {a}")
        check_arg_text(a, "argomento ffmpeg")
        if prev == "-i" and not a.startswith("-"):
            # input: se non è un grafo lavfi (già scansionato sopra) deve essere un file dentro ROOT
            is_lavfi = i >= 3 and args[i - 3] == "-f" and args[i - 2] == "lavfi"
            if not is_lavfi:
                check_path(a, "input ffmpeg")


# ---------------------------------------------------------------- modelli job

class _Base(BaseModel):
    model_config = ConfigDict(extra="forbid")
    timeout_seconds: int = Field(DEFAULT_TIMEOUT, ge=1, le=MAX_TIMEOUT)


class TranscribeJob(_Base):
    type: Literal["transcribe"]
    input: str
    model: str = "large-v3"
    language: str = Field("it", pattern=r"^([a-z]{2,3}|auto)$")
    output: Optional[str] = None


class FfmpegJob(_Base):
    type: Literal["ffmpeg"]
    tool: Literal["ffmpeg", "ffprobe"] = "ffmpeg"
    args: List[str] = Field(min_length=1, max_length=500)


class RemotionJob(_Base):
    type: Literal["remotion"]
    composition: str = Field(pattern=r"^[A-Za-z0-9][A-Za-z0-9_\-]*$")
    props_file: Optional[str] = None
    output: str


class PythonJob(_Base):
    type: Literal["python"]
    script: str
    args: List[str] = Field(default_factory=list, max_length=200)


JobModel = TypeAdapter(Annotated[Union[TranscribeJob, FfmpegJob, RemotionJob, PythonJob], Field(discriminator="type")])


# ---------------------------------------------------------------- esecuzione

def find_tool(name: str) -> str:
    exe = shutil.which(name)
    if exe:
        return exe
    for d in (Path(os.environ.get("LOCALAPPDATA", "")) / "Microsoft" / "WinGet" / "Links",):
        c = d / f"{name}.exe"
        if c.exists():
            return str(c)
    raise JobError(f"{name}.exe non trovato")


def run_cmd(cmd: List[str], cwd: Path, job_log: Path, timeout: int) -> int:
    """Esegue senza shell; stdout/stderr nel log del job; termina l'intero albero al timeout."""
    with open(job_log, "a", encoding="utf-8", errors="replace") as lf:
        lf.write(f"$ {subprocess.list2cmdline(cmd)}\n\n")
        lf.flush()
        p = subprocess.Popen(
            cmd, cwd=str(cwd), stdin=subprocess.DEVNULL, stdout=lf, stderr=subprocess.STDOUT,
            shell=False, creationflags=NO_WINDOW,
        )
        # annullamento: un file jobs/cancel/<nome job> (o jobs/cancel/TUTTI) ferma il job in corso
        cancel_dir = ROOT / "jobs" / "cancel"
        cancel_dir.mkdir(parents=True, exist_ok=True)
        t_end = time.time() + timeout
        while True:
            try:
                return p.wait(timeout=2)
            except subprocess.TimeoutExpired:
                pass
            motivo = None
            if time.time() > t_end:
                motivo = f"timeout dopo {timeout}s"
            for c in (cancel_dir / job_log.stem, cancel_dir / "TUTTI"):
                if c.exists():
                    motivo = "annullato"
                    try:
                        c.rename(c.with_suffix(".fatto"))
                    except OSError:
                        pass
            if motivo:
                subprocess.run(["taskkill", "/T", "/F", "/PID", str(p.pid)], capture_output=True, creationflags=NO_WINDOW)
                p.wait()
                raise JobError(motivo)


def execute(name: str, job, job_log: Path) -> dict:
    """Ritorna dict con gli output; solleva JobError se fallisce."""
    out = {"outputs": []}
    if isinstance(job, TranscribeJob):
        src = check_path(job.input, "input")
        if not src.is_file():
            raise JobError(f"input non trovato: {src}")
        if job.model not in WHISPER_MODELS:
            raise JobError(f"modello non ammesso: {job.model}")
        dest = check_path(job.output, "output") if job.output else DONE / f"{name}.transcript.json"
        dest.parent.mkdir(parents=True, exist_ok=True)
        cmd = [str(VENV_PYTHON), "-u", str(ENGINE / "transcribe_cli.py"), str(src),
               "--model", job.model, "--language", job.language, "--output", str(dest)]
        rc = run_cmd(cmd, ROOT, job_log, job.timeout_seconds)
        if rc != 0 or not dest.exists():
            raise JobError(f"trascrizione fallita (codice {rc})")
        data = json.loads(dest.read_text(encoding="utf-8"))
        out["outputs"] = [str(dest)]
        out["info"] = {k: data.get(k) for k in ("model", "language", "duration", "load_seconds",
                                                 "transcribe_seconds", "fallback_from")}
        out["info"]["words"] = sum(len(s["words"]) for s in data["segments"])
        return out

    if isinstance(job, FfmpegJob):
        validate_ffmpeg_args(job.args)
        exe = find_tool(job.tool)
        cmd = [exe] + (["-nostdin", "-hide_banner"] if job.tool == "ffmpeg" else ["-hide_banner"]) + job.args
        started = time.time()
        rc = run_cmd(cmd, ROOT, job_log, job.timeout_seconds)
        if rc != 0:
            raise JobError(f"{job.tool} ha restituito codice {rc}")
        last = job.args[-1]
        if not last.startswith("-"):
            try:
                p = check_path(last)
                if p.is_file() and p.stat().st_mtime >= started - 1:
                    out["outputs"] = [str(p)]
            except JobError:
                pass
        return out

    if isinstance(job, RemotionJob):
        if not REMOTION_CLI.is_file():
            raise JobError("remotion non installato in motion\\")
        dest = check_path(job.output, "output")
        dest.parent.mkdir(parents=True, exist_ok=True)
        cmd = [find_tool("node"), str(REMOTION_CLI), "render", job.composition, str(dest)]
        if job.props_file:
            pf = check_path(job.props_file, "props_file")
            if not pf.is_file():
                raise JobError(f"props_file non trovato: {pf}")
            cmd.append(f"--props={pf}")
        rc = run_cmd(cmd, MOTION, job_log, job.timeout_seconds)
        if rc != 0 or not dest.exists():
            raise JobError(f"remotion render fallito (codice {rc})")
        out["outputs"] = [str(dest)]
        return out

    if isinstance(job, PythonJob):
        script = Path(job.script)
        script = (ENGINE / script) if not script.is_absolute() else script
        script = script.resolve()
        if not script.is_relative_to(ENGINE) or script.suffix.lower() != ".py" or not script.is_file():
            raise JobError(f"script ammesso solo se .py dentro {ENGINE}: {job.script}")
        for a in job.args:
            check_arg_text(a, "argomento python")
        rc = run_cmd([str(VENV_PYTHON), "-u", str(script)] + job.args, ROOT, job_log, job.timeout_seconds)
        if rc != 0:
            raise JobError(f"script terminato con codice {rc}")
        return out

    raise JobError("tipo di job non gestito")


def tail(path: Path, n: int = 3000) -> str:
    try:
        return path.read_text(encoding="utf-8", errors="replace")[-n:]
    except OSError:
        return ""


def process(job_path: Path) -> None:
    """job_path è già in running\\."""
    name = job_path.stem
    job_log = LOGS / f"{name}.log"
    t0 = time.time()
    result = {"job": name, "type": None, "status": "failed", "started": datetime.now().isoformat(timespec="seconds"),
              "duration_seconds": 0, "outputs": [], "error": None}
    try:
        try:
            raw = json.loads(job_path.read_text(encoding="utf-8-sig"))
        except Exception as e:
            raise JobError(f"JSON non valido: {e}")
        result["type"] = raw.get("type") if isinstance(raw, dict) else None
        try:
            job = JobModel.validate_python(raw)
        except Exception as e:
            raise JobError(f"job non valido: {str(e)[:800]}")
        log.info("avvio %s (%s)", name, job.type)
        res = execute(name, job, job_log)
        result.update(res)
        result["status"] = "done"
    except JobError as e:
        result["error"] = str(e)
    except Exception as e:  # errore imprevisto: il worker non deve cadere
        result["error"] = f"{type(e).__name__}: {e}"
        job_log.parent.mkdir(exist_ok=True)
        with open(job_log, "a", encoding="utf-8") as lf:
            lf.write(traceback.format_exc())
    result["duration_seconds"] = round(time.time() - t0, 2)
    result["finished"] = datetime.now().isoformat(timespec="seconds")
    if result["status"] != "done":
        result["log_tail"] = tail(job_log)
    dest_dir = DONE if result["status"] == "done" else FAILED
    (dest_dir / f"{name}.result.json").write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
    os.replace(job_path, dest_dir / job_path.name)
    log.info("fine %s: %s in %.1fs %s", name, result["status"], result["duration_seconds"], result["error"] or "")


def recover_interrupted() -> None:
    for p in RUNNING.glob("*.json"):
        if p.name.endswith(".result.json"):
            continue
        res = {"job": p.stem, "status": "failed", "error": "interrotto (worker chiuso durante l'esecuzione)",
               "finished": datetime.now().isoformat(timespec="seconds"), "outputs": [], "duration_seconds": 0}
        (FAILED / f"{p.stem}.result.json").write_text(json.dumps(res, ensure_ascii=False, indent=2), encoding="utf-8")
        os.replace(p, FAILED / p.name)
        log.warning("job interrotto spostato in failed: %s", p.name)


def next_job() -> Optional[Path]:
    for p in sorted(QUEUE.glob("*.json"), key=lambda x: (x.stat().st_mtime, x.name)):
        if p.name.endswith(".result.json"):
            continue
        target = RUNNING / p.name
        try:
            os.replace(p, target)  # fallisce se il file è ancora aperto da chi lo scrive
        except OSError:
            continue
        return target
    return None


def main() -> int:
    for d in (QUEUE, RUNNING, DONE, FAILED, LOGS):
        d.mkdir(parents=True, exist_ok=True)
    handler = logging.handlers.RotatingFileHandler(LOGS / "worker.log", maxBytes=2_000_000, backupCount=5, encoding="utf-8")
    handler.setFormatter(logging.Formatter("%(asctime)s %(levelname)s %(message)s"))
    log.addHandler(handler)
    log.setLevel(logging.INFO)

    lock = open(LOGS / "worker.lock", "a+")  # istanza unica
    try:
        lock.seek(0)
        msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
    except OSError:
        log.info("un'altra istanza è già attiva, esco")
        return 0

    os.chdir(ROOT)
    log.info("worker avviato (pid %s)", os.getpid())
    recover_interrupted()
    while True:
        try:
            job = next_job()
            if job:
                process(job)
                continue
        except Exception:
            log.error("errore nel ciclo: %s", traceback.format_exc())
        time.sleep(POLL_SECONDS)


if __name__ == "__main__":
    sys.exit(main())
