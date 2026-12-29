"""CoachLLM: backend ollama | claude_cli | off, con cooldown, timeout e fallback a tabella fissa."""
from __future__ import annotations

import json
import pathlib
import re
import shutil
import subprocess
import threading
import time
import urllib.request
from dataclasses import dataclass

ROOT = pathlib.Path(__file__).resolve().parents[1]


@dataclass
class Suggestion:
    t: float
    testo: str
    perche: str = ""
    priorita: str = "media"
    fonte: str = "llm"      # llm | fallback


def valida(raw: str) -> dict | None:
    """JSON rigoroso: se non valido si scarta."""
    if not raw:
        return None
    raw = raw.strip()
    m = re.search(r"\{.*\}", raw, re.S)
    if not m:
        return None
    try:
        d = json.loads(m.group(0))
    except json.JSONDecodeError:
        return None
    if not isinstance(d, dict) or not {"suggerimento", "priorita"} <= d.keys():
        return None
    if d["priorita"] not in ("alta", "media", "bassa"):
        return None
    if not isinstance(d["suggerimento"], str) or not isinstance(d.get("perche", ""), str):
        return None
    d["suggerimento"] = " ".join(d["suggerimento"].split()[:20]).strip(" '\"“”«»")
    d["perche"] = " ".join(d.get("perche", "").split()[:12])
    return d


def _parole(t: str) -> set[str]:
    return {w for w in "".join(c if c.isalnum() else " " for c in t.lower()).split() if len(w) >= 5}


def _affine(suggerimento: str, domanda: str) -> bool:
    """Il suggerimento del modello deve restare nel passo del manuale: almeno 2 parole chiave in comune."""
    return len(_parole(suggerimento) & _parole(domanda)) >= 2


class Coach:
    def __init__(self, cfg: dict, get_state, on_suggestion, log=print):
        self.c = cfg["coach"]
        self.get_state = get_state            # () -> dict (fase, ratio, checklist, ultimo allarme) + testo recente
        self.on_suggestion = on_suggestion    # (Suggestion)
        self.log = log
        self.system = (ROOT / "prompts" / "coach_system.md").read_text(encoding="utf-8")
        self.playbook = (ROOT / "playbook.md").read_text(encoding="utf-8") if (ROOT / "playbook.md").exists() else ""
        self.lead_note = ""
        self.last_call = -1e9          # tempo media dell'ultima chiamata
        self.last_periodic_words = 0
        self.busy = threading.Lock()
        self.ollama_ok: bool | None = None
        self.ollama_checked = 0.0
        self.n_ok = self.n_fallback = self.n_timeout = 0
        self.ultima_latenza = 0.0
        self.disabilitato = self.c["backend"] == "off"

    def carica_lead(self, path: pathlib.Path | None = None):
        p = path or ROOT / "lead.md"
        testo = p.read_text(encoding="utf-8") if p.exists() else ""
        self.lead_note = "" if "Nome Cognome" in testo else testo[:3000]   # il template non compilato non e' una nota

    # -------------------------------------------------------------- disponibilita'
    def backend_disponibile(self) -> bool:
        b = self.c["backend"]
        if b == "off":
            return False
        if b == "claude_cli":
            return shutil.which("claude") is not None
        now = time.time()
        if self.ollama_ok is None or (not self.ollama_ok and now - self.ollama_checked > 60):
            self.ollama_checked = now
            try:
                base = self.c["ollama_url"].split("/api/")[0]
                urllib.request.urlopen(base + "/api/tags", timeout=0.6).read()
                self.ollama_ok = True
            except Exception:  # noqa: BLE001
                self.ollama_ok = False
        return bool(self.ollama_ok)

    def riscalda(self):
        """Carica il modello Ollama in VRAM prima della call, cosi' la prima risposta non sfora gli 8 s."""
        if self.c["backend"] != "ollama" or not self.backend_disponibile():
            return
        def _w():
            try:
                self._ollama([{"role": "user", "content": "ok"}], timeout=60, num_predict=2, json_fmt=False)
                self.log("[coach] modello Ollama pronto")
            except Exception as e:  # noqa: BLE001
                self.log(f"[coach] riscaldamento fallito: {e}")
        threading.Thread(target=_w, daemon=True).start()

    # -------------------------------------------------------------------- richieste
    def richiedi(self, now: float, motivo: str, fallback: str | None = None, immediato: bool = False,
                 manuale: bool = False):
        """Lancia una richiesta in un thread. `fallback` = suggerimento da tabella se l'LLM non risponde."""
        if not immediato and now - self.last_call < self.c["cooldown_s"]:
            return False
        if not self.busy.acquire(blocking=False):
            if fallback:
                self.on_suggestion(Suggestion(now, fallback, "da tabella", "alta", "fallback"))
                self.n_fallback += 1
            return False
        self.last_call = now
        threading.Thread(target=self._run, args=(now, motivo, fallback, manuale), daemon=True, name="coach").start()
        return True

    def _run(self, now: float, motivo: str, fallback: str | None, manuale: bool = False):
        t0 = time.time()
        try:
            if not self.backend_disponibile():
                raise RuntimeError("backend non disponibile")
            msgs = self._messaggi(motivo)
            raw = self._ollama(msgs) if self.c["backend"] == "ollama" else self._claude(msgs)
            d = valida(raw)
            self.ultima_latenza = time.time() - t0
            if d is None:
                raise ValueError("JSON non valido")
            self.n_ok += 1
            testo, fonte = d["suggerimento"].strip(), "llm"
            if manuale and testo and fallback and ("?" not in testo or not _affine(testo, fallback)):
                testo, fonte = fallback, "manuale"      # il 3B e' uscito dal manuale: vale la domanda del manuale
            if d["priorita"] == "bassa" and not testo:
                return
            if testo:
                self.on_suggestion(Suggestion(now, testo, d["perche"], d["priorita"], fonte))
        except Exception as e:  # noqa: BLE001
            self.log(f"[coach] {motivo}: {e}")
            if isinstance(e, TimeoutError) or "timed out" in str(e):
                self.n_timeout += 1
            if fallback:
                self.n_fallback += 1
                self.on_suggestion(Suggestion(now, fallback, "da tabella", "alta", "fallback"))
        finally:
            self.busy.release()

    def _messaggi(self, motivo: str) -> list[dict]:
        st = self.get_state()
        sistema = self.system + "\n\n# PLAYBOOK\n" + self.playbook
        if self.lead_note:
            sistema += "\n\n# NOTA SUL LEAD\n" + self.lead_note
        stato = (f"Fase: {st['fase']} ({st['minuti']:.0f} min). Tuo tempo di parola: {st['ratio']:.0%}. "
                 f"Monologo attuale: {st['monologo']:.0f}s. Checklist: {st['checklist']}. "
                 f"Ultimo allarme: {st['ultimo_allarme'] or 'nessuno'}. Evento: {motivo}.")
        if st.get("passo"):
            m = st["manuale"]
            stato += (f"\nMANUALE: fatti {len(m['fatti'])}/{m['totale']} ({', '.join(m['fatti']) or 'nessuno'}). "
                      f"PROSSIMO PASSO: {st['passo'][1]} - domanda tipo: \"{st['passo'][2]}\"")
        utente = f"TRASCRIZIONE (ultimi minuti):\n{st['trascrizione']}\n\nSTATO: {stato}\nRispondi solo con JSON."
        return [{"role": "system", "content": sistema}, {"role": "user", "content": utente}]

    def _ollama(self, msgs, timeout=None, num_predict=140, json_fmt=True) -> str:
        body = dict(model=self.c["ollama_model"], messages=msgs, stream=False, keep_alive="30m",
                    options=dict(temperature=0.3, num_ctx=3072, num_predict=num_predict))
        if json_fmt:
            body["format"] = "json"
        req = urllib.request.Request(self.c["ollama_url"], json.dumps(body).encode(),
                                     {"Content-Type": "application/json"})
        with urllib.request.urlopen(req, timeout=timeout or self.c["timeout_s"]) as r:
            return json.loads(r.read())["message"]["content"]

    def _claude(self, msgs) -> str:
        prompt = "\n\n".join(m["content"] for m in msgs)
        p = subprocess.run(["claude", "-p", "--output-format", "json"], input=prompt, capture_output=True,
                           text=True, encoding="utf-8", timeout=self.c["timeout_s"] + 20)
        if p.returncode != 0:
            raise RuntimeError(p.stderr[:200])
        return json.loads(p.stdout).get("result", "")
