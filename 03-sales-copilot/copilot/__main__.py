"""Avvio: UI + pipeline (live o replay).

  python -m copilot                               # live (F8 avvia/ferma)
  python -m copilot --lead "Mario Rossi"
  python -m copilot --replay file.mp4 --speed 4 [--from 21:30 --to 25:00] [--headless]
"""
from __future__ import annotations

import argparse
import os
import pathlib
import sys
import threading
import time

import yaml

ROOT = pathlib.Path(__file__).resolve().parents[1]


def carica_config(path: str | None = None) -> dict:
    return yaml.safe_load(pathlib.Path(path or ROOT / "config.yaml").read_text(encoding="utf-8"))


def nome_lead_da_file() -> str | None:
    p = ROOT / "lead.md"
    if p.exists() and "Nome Cognome" not in p.read_text(encoding="utf-8"):
        for riga in p.read_text(encoding="utf-8").splitlines():
            r = riga.strip().lstrip("#").strip()
            if r:
                return r.split("–")[0].split("-")[0].strip()[:40] or None
    return None


def main(argv=None):
    ap = argparse.ArgumentParser(prog="copilot")
    ap.add_argument("--config")
    ap.add_argument("--lead", help="nome del lead (cartella sessione); default: prima riga di lead.md")
    ap.add_argument("--replay", help="registrazione Meet con 3 tracce audio")
    ap.add_argument("--speed", type=float, default=1.0, help="velocita' replay; 0 = massima (STT sincrono)")
    ap.add_argument("--from", dest="da", help="inizio finestra replay (mm:ss)")
    ap.add_argument("--to", dest="a", help="fine finestra replay (mm:ss)")
    ap.add_argument("--headless", action="store_true", help="senza UI (stampa gli eventi)")
    ap.add_argument("--no-llm", action="store_true", help="solo regole + fallback")
    ap.add_argument("--no-wav", action="store_true")
    ap.add_argument("--beam", type=int, help="beam_size STT (override config)")
    ap.add_argument("--sessions-dir")
    ap.add_argument("--devices", action="store_true", help="elenca i dispositivi audio e esci")
    args = ap.parse_args(argv)

    if args.devices:
        return elenca_dispositivi()
    cfg = carica_config(args.config)
    if args.beam:
        cfg["stt"]["beam_size"] = args.beam
    if args.no_llm:
        cfg["coach"]["backend"] = "off"
    lead = args.lead or nome_lead_da_file() or "lead"

    from .pipeline import Pipeline
    from . import replay as rp

    sync = bool(args.replay and args.headless and args.speed == 0)
    pipe = Pipeline(cfg, lead=lead, sync_stt=sync, record_wav=not args.no_wav, sessions_dir=args.sessions_dir,
                    log=lambda m: print(m, flush=True))

    if args.replay:
        return run_replay(args, cfg, pipe, rp)
    return run_live(args, cfg, pipe)


def elenca_dispositivi():
    import pyaudiowpatch as pa
    p = pa.PyAudio()
    w = p.get_host_api_info_by_type(pa.paWASAPI)
    print("Predefiniti WASAPI -> ingresso:", p.get_device_info_by_index(w["defaultInputDevice"])["name"],
          "| uscita:", p.get_device_info_by_index(w["defaultOutputDevice"])["name"])
    for i in range(p.get_device_count()):
        d = p.get_device_info_by_index(i)
        if d["hostApi"] == w["index"] and d["maxInputChannels"] > 0:
            tipo = "LOOPBACK" if d.get("isLoopbackDevice") else "mic"
            print(f"  [{i}] {tipo:9} {d['name']}")
    print("Per forzarne uno: audio.mic_device / audio.loopback_device in config.yaml")
    return 0


def run_replay(args, cfg, pipe, rp):
    ini, fin = rp.parse_tempo(args.da), rp.parse_tempo(args.a)
    mic, loop = rp.estrai(args.replay, ini, fin)
    stop = threading.Event()

    def lavoro():
        pipe.stt.pronto.wait()
        if pipe.stt.errore:
            print("STT non disponibile:", pipe.stt.errore)
            return
        pipe.start_session(t_offset=0.0 if ini is None else ini)
        # in replay la fase si calcola dall'inizio della registrazione (offset = tempo media)
        pipe.rules.t_start = 0.0
        rp.alimenta(pipe, mic, loop, args.speed, stop, progress=lambda t: print(f"  .. {t / 60:.1f} min", flush=True)
                    if args.headless else None)
        d = pipe.stop_session()
        print("Sessione:", d)
        stop.set()

    if args.headless:
        _stampa_eventi(pipe)
        lavoro()
        pipe.chiudi()
        return 0

    from .ui import OverlayUI
    ui = OverlayUI(cfg, pipe, replay_stop=stop)
    th = threading.Thread(target=lavoro, daemon=True)
    th.start()
    ui.run(auto_close_when=stop)
    stop.set()
    pipe.chiudi()
    return 0


def _stampa_eventi(pipe):
    """Modalita' headless: stampa allarmi/suggerimenti/frasi mentre arrivano."""
    orig_u = pipe.on_utterance
    orig_s = pipe.on_suggestion

    def mm(t):
        return f"{int(t) // 60:02d}:{int(t) % 60:02d}"

    def on_u(u):
        print(f"[{mm(u.t_start)}] {u.speaker[:3]}: {u.text[:110]}", flush=True)
        n0 = len(pipe.rules.alarms)
        orig_u(u)
        for a in pipe.rules.alarms[n0:]:
            print(f"   >>> {'BANNER' if a.kind == 'verde' else 'ALLARME'} [{mm(a.t)}] {a.testo}", flush=True)

    def on_s(s):
        print(f"   >>> SUGGERIMENTO ({s.fonte}) {s.testo}", flush=True)
        orig_s(s)

    pipe.on_utterance = on_u
    pipe.stt.on_utterance = on_u
    pipe.on_suggestion = on_s
    pipe.coach.on_suggestion = on_s
    orig_tick = pipe.rules.tick

    def tick(now):
        before = len(pipe.rules.alarms)
        orig_tick(now)
        for a in pipe.rules.alarms[before:]:
            print(f"   >>> ALLARME [{mm(a.t)}] {a.testo}", flush=True)
    pipe.rules.tick = tick


def run_live(args, cfg, pipe):
    from .audio import LiveAudio
    from .ui import OverlayUI
    ui = OverlayUI(cfg, pipe)
    audio = LiveAudio(cfg, pipe, log=lambda m: print(m, flush=True))
    ui.audio = audio
    ui.run()
    audio.stop()
    pipe.chiudi()
    return 0


if __name__ == "__main__":
    sys.exit(main())
