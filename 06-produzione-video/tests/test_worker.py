"""Worker: percorsi confinati nella radice, argomenti ffmpeg, formato dei job, ciclo di vita di un job."""
import json
import os
import shutil

import pytest

if os.name != "nt":
    pytest.skip("il worker usa il blocco dei file di Windows", allow_module_level=True)

import worker as W


@pytest.fixture
def radice(tmp_path, monkeypatch):
    root = tmp_path.resolve()
    monkeypatch.setattr(W, "ROOT", root)
    for nome, rel in {"QUEUE": "jobs/queue", "RUNNING": "jobs/running", "DONE": "jobs/done",
                      "FAILED": "jobs/failed", "LOGS": "logs", "ENGINE": "engine"}.items():
        (root / rel).mkdir(parents=True)
        monkeypatch.setattr(W, nome, root / rel)
    return root


def accoda(radice, nome, job):
    p = W.QUEUE / f"{nome}.json"
    p.write_text(job if isinstance(job, str) else json.dumps(job), encoding="utf-8")
    return p


def esito(cartella, nome):
    return json.loads((cartella / f"{nome}.result.json").read_text(encoding="utf-8"))


def test_radice_e_la_cartella_del_progetto():
    assert (W.ROOT / "engine" / "worker.py").is_file()


def test_percorso_relativo_risolto_dentro_la_radice(radice):
    assert W.check_path("video/a.mov") == radice / "video" / "a.mov"


@pytest.mark.parametrize("p", ["../fuori.mov", "C:/Windows/win.ini", "a/../../b", "", "a\x00b"])
def test_percorso_fuori_radice_rifiutato(radice, p):
    with pytest.raises(W.JobError):
        W.check_path(p)


@pytest.mark.parametrize("a", [
    "../x", "\\\\server\\quota", "//server/quota", "https://example.com/a.mp4", "/etc/passwd",
    "movie=C\\:/Windows/a.mp4", "C:/Windows/a.mp4", "x" * 8193,
])
def test_argomento_che_esce_dalla_radice_rifiutato(radice, a):
    with pytest.raises(W.JobError):
        W.check_arg_text(a)


@pytest.mark.parametrize("args", [
    ["-safe", "0", "-i", "lista.txt", "a.mp4"],
    ["-protocol_whitelist", "file", "-i", "a.mov", "b.mp4"],
    ["-f", "gdigrab", "-i", "desktop", "a.mp4"],
    ["-f", "dshow", "-i", "audio", "a.wav"],
    ["-i", "a.mov", "-"],
    ["-i", "../a.mov", "b.mp4"],
])
def test_argomenti_ffmpeg_vietati(radice, args):
    with pytest.raises(W.JobError):
        W.validate_ffmpeg_args(args)


def test_argomenti_ffmpeg_ammessi(radice):
    W.validate_ffmpeg_args(["-y", "-i", "a.mov", "-vf", "scale=960:-2,fps=15", "-c:v", "libx264", "b.mp4"])
    W.validate_ffmpeg_args(["-f", "lavfi", "-i", "color=c=black:s=64x64:d=1", "-f", "null", "-"])


@pytest.mark.parametrize("raw", [
    {"type": "shell", "command": "dir"},
    {"type": "ffmpeg", "args": ["a"], "timeout": 5},
    {"type": "ffmpeg", "tool": "cmd", "args": ["a"]},
    {"type": "ffmpeg", "args": []},
    {"type": "remotion", "composition": "Punti; del", "output": "a.mp4"},
    {"type": "python", "script": "a.py", "timeout_seconds": 0},
])
def test_job_non_previsto_rifiutato(raw):
    with pytest.raises(Exception):
        W.JobModel.validate_python(raw)


def test_json_rotto_finisce_in_failed_senza_fermare_il_worker(radice):
    accoda(radice, "rotto", "{non json")
    W.process(W.next_job())
    assert "JSON non valido" in esito(W.FAILED, "rotto")["error"]
    assert (W.FAILED / "rotto.json").is_file() and not list(W.RUNNING.iterdir())


def test_script_python_solo_dentro_engine(radice):
    (radice / "fuori.py").write_text("print(1)", encoding="utf-8")
    accoda(radice, "fuori", {"type": "python", "script": "../fuori.py"})
    W.process(W.next_job())
    assert "script ammesso solo" in esito(W.FAILED, "fuori")["error"]


def test_ordine_della_coda_per_data(radice):
    for i, nome in enumerate(["zeta", "alfa"]):
        os.utime(accoda(radice, nome, "{}"), (1000 + i, 1000 + i))
    assert [W.next_job().stem, W.next_job().stem] == ["zeta", "alfa"]
    assert W.next_job() is None


def test_job_interrotto_recuperato_come_fallito(radice):
    (W.RUNNING / "meta.json").write_text("{}", encoding="utf-8")
    W.recover_interrupted()
    assert "interrotto" in esito(W.FAILED, "meta")["error"]
    assert not list(W.RUNNING.iterdir())


@pytest.mark.skipif(not shutil.which("ffmpeg"), reason="ffmpeg non installato")
def test_job_ffmpeg_completo(radice):
    accoda(radice, "prova", {"type": "ffmpeg", "args": [
        "-y", "-f", "lavfi", "-i", "testsrc=size=64x64:rate=10:duration=1", "-c:v", "libx264", "uscita.mp4"]})
    W.process(W.next_job())
    r = esito(W.DONE, "prova")
    assert r["status"] == "done" and r["outputs"] == [str(radice / "uscita.mp4")]


@pytest.mark.skipif(not shutil.which("ffmpeg"), reason="ffmpeg non installato")
def test_annullamento_e_timeout(radice):
    lungo = ["-re", "-f", "lavfi", "-i", "testsrc=size=64x64:rate=10:duration=60", "-f", "null", "-"]
    (radice / "jobs" / "cancel").mkdir()
    (radice / "jobs" / "cancel" / "ferma").touch()
    accoda(radice, "ferma", {"type": "ffmpeg", "args": lungo})
    W.process(W.next_job())
    assert esito(W.FAILED, "ferma")["error"] == "annullato"
    accoda(radice, "lento", {"type": "ffmpeg", "args": lungo, "timeout_seconds": 1})
    W.process(W.next_job())
    assert "timeout" in esito(W.FAILED, "lento")["error"]
