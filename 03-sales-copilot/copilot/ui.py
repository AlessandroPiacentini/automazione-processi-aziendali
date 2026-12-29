"""Overlay tkinter: sempre in primo piano, mai in primo piano *attivo* (WS_EX_NOACTIVATE), 440x240."""
from __future__ import annotations

import ctypes
import queue
import threading
import tkinter as tk

COL = {"verde": "#3fb950", "giallo": "#d29922", "rosso": "#f85149", "grigio": "#8b949e"}
BG, BG2, FG, DIM = "#10141a", "#1b222c", "#e6edf3", "#8b949e"

GWL_EXSTYLE = -20
WS_EX_NOACTIVATE, WS_EX_TOOLWINDOW, WS_EX_TOPMOST = 0x08000000, 0x00000080, 0x00000008


def mmss(t: float) -> str:
    t = max(0, int(t))
    return f"{t // 60:02d}:{t % 60:02d}"


class OverlayUI:
    def __init__(self, cfg: dict, pipe, replay_stop: threading.Event | None = None):
        self.cfg, self.pipe = cfg, pipe
        self.u = cfg["ui"]
        self.audio = None
        self.replay = replay_stop is not None
        self.replay_stop = replay_stop
        self.cmd: queue.Queue[str] = queue.Queue()
        self.msg = ("Hai avvisato il lead della registrazione?  ·  Usa le cuffie.  ·  F8 = avvia", "grigio")
        self.msg_until = 0.0
        self.salvando = False
        self.nascosta = False
        self.ultimo_salvataggio: str | None = None
        self.root = tk.Tk()
        self._costruisci()

    # ----------------------------------------------------------------- layout
    def _costruisci(self):
        r, u = self.root, self.u
        r.overrideredirect(True)
        r.attributes("-topmost", True)
        r.attributes("-alpha", u["alpha"])
        r.configure(bg=BG)
        w, h = u["width"], u["height"]
        x = u["x"] if u["x"] is not None else r.winfo_screenwidth() - w - 20
        r.geometry(f"{w}x{h}+{x}+{u['y']}")

        self.l_fase = tk.Label(r, text="", bg=BG, fg=FG, font=("Segoe UI Semibold", 11), anchor="w")
        self.l_fase.place(x=10, y=6, width=w - 20, height=22)
        self.l_obiet = tk.Label(r, text="", bg=BG, fg=DIM, font=("Segoe UI", 8), anchor="w")
        self.l_obiet.place(x=10, y=27, width=w - 20, height=16)

        self.bar = tk.Canvas(r, bg=BG2, highlightthickness=0)
        self.bar.place(x=10, y=48, width=w - 20, height=20)
        self.l_mono = tk.Label(r, text="", bg=BG, fg=FG, font=("Segoe UI", 9), anchor="w")
        self.l_mono.place(x=10, y=70, width=w - 20, height=18)

        self.l_check = tk.Label(r, text="", bg=BG, fg=FG, font=("Segoe UI", 9), anchor="w")
        self.l_check.place(x=10, y=90, width=w - 20, height=20)

        self.l_alarm = tk.Label(r, text="", bg=BG, fg="white", font=("Segoe UI Semibold", 11), anchor="w",
                                justify="left", wraplength=w - 30)
        self.l_alarm.place(x=10, y=112, width=w - 20, height=40)

        self.l_sugg = tk.Label(r, text="", bg=BG, fg=FG, font=("Segoe UI", 13), anchor="nw", justify="left",
                               wraplength=w - 24)
        self.l_sugg.place(x=10, y=154, width=w - 20, height=62)

        self.l_stato = tk.Label(r, text="", bg=BG, fg=DIM, font=("Segoe UI", 7), anchor="w")
        self.l_stato.place(x=10, y=h - 18, width=w - 20, height=14)

        for wdg in (r, self.l_fase, self.l_obiet, self.l_mono, self.l_check, self.l_alarm, self.l_sugg, self.l_stato):
            wdg.bind("<ButtonPress-1>", self._drag_start)
            wdg.bind("<B1-Motion>", self._drag_move)

    def _drag_start(self, e):
        self._dx, self._dy = e.x_root - self.root.winfo_x(), e.y_root - self.root.winfo_y()

    def _drag_move(self, e):
        self.root.geometry(f"+{e.x_root - self._dx}+{e.y_root - self._dy}")

    def _no_activate(self):
        try:
            self.root.update_idletasks()
            hwnd = ctypes.windll.user32.GetAncestor(self.root.winfo_id(), 2) or self.root.winfo_id()
            st = ctypes.windll.user32.GetWindowLongW(hwnd, GWL_EXSTYLE)
            ctypes.windll.user32.SetWindowLongW(hwnd, GWL_EXSTYLE,
                                                st | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST)
        except Exception as e:  # noqa: BLE001
            print("[ui] NOACTIVATE non applicato:", e)

    # ------------------------------------------------------------------ hotkey
    def _hotkeys(self):
        try:
            import keyboard
            u = self.u
            keyboard.add_hotkey(u["hotkey_start"].lower(), lambda: self.cmd.put("toggle"))
            keyboard.add_hotkey(u["hotkey_mark"].lower(), lambda: self.cmd.put("mark"))
            keyboard.add_hotkey(u["hotkey_hide"].lower(), lambda: self.cmd.put("hide"))
        except Exception as e:  # noqa: BLE001
            print("[ui] hotkey globali non disponibili:", e)
            self.root.bind("<F8>", lambda e: self.cmd.put("toggle"))

    def _messaggio(self, testo: str, colore: str = "grigio", secondi: float = 6.0):
        import time
        self.msg = (testo, colore)
        self.msg_until = time.time() + secondi

    def _esegui_comandi(self):
        import time
        while True:
            try:
                c = self.cmd.get_nowait()
            except queue.Empty:
                return
            if c == "toggle" and not self.replay:
                if self.pipe.running:
                    self._ferma()
                elif not self.salvando:
                    if not self.pipe.pronto:
                        self._messaggio("Modello in caricamento, attendi…", "giallo")
                    else:
                        self.pipe.start_session()
                        self._messaggio("Sessione avviata", "verde", 4)
            elif c == "mark":
                self.pipe.segna()
                self._messaggio("Momento segnato", "verde", 3)
            elif c == "hide":
                self.nascosta = not self.nascosta
                (self.root.withdraw if self.nascosta else self.root.deiconify)()
                if not self.nascosta:
                    self.root.after(50, self._no_activate)

    def _ferma(self):
        self.salvando = True
        self._messaggio("Salvataggio in corso…", "giallo", 120)

        def lavoro():
            d = self.pipe.stop_session()
            self.ultimo_salvataggio = d
            self.salvando = False
            self._messaggio(f"Salvata: {d}", "verde", 30)
        threading.Thread(target=lavoro, daemon=True).start()

    # ---------------------------------------------------------------- aggiorna
    def _aggiorna(self):
        import time
        self._esegui_comandi()
        s = self.pipe.ui_state()
        if self.audio and not self.audio.attivo and not self.replay:
            try:
                self.audio.start()
            except Exception as e:  # noqa: BLE001
                self._messaggio(f"Audio non disponibile: {e}", "rosso", 10)
        if not s["running"] and not self.salvando:
            self.l_fase.config(text="PRONTO · F8 avvia" if s["pronto"] else "Carico il modello vocale…",
                               fg=COL["verde"] if s["pronto"] else COL["giallo"])
            self.l_obiet.config(text="")
            self.l_check.config(text="")
            self.l_mono.config(text="")
            self.bar.delete("all")
            testo, col = self.msg
            self.l_alarm.config(text="", bg=BG)
            self.l_sugg.config(text=testo, fg=COL.get(col, FG))
        else:
            self._disegna(s)
            if time.time() < self.msg_until and self.salvando:
                self.l_sugg.config(text=self.msg[0], fg=COL.get(self.msg[1], FG))
        stato = []
        if s["stt_errore"]:
            stato.append("STT ERRORE")
        else:
            stato.append("STT ok" if s["pronto"] else "STT carico…")
        if s["stt_coda"] > 2:
            stato.append(f"coda {s['stt_coda']}")
        stato.append({True: "LLM ok", False: "LLM spento (solo regole)", None: "LLM ?"}[s["llm_ok"]])
        if self.audio and self.audio.attivo:
            m, l = self.audio.livelli()
            stato.append(f"mic {m:.0f} dB · lead {l:.0f} dB")
        self.l_stato.config(text="  ·  ".join(stato))
        if self.replay and self.replay_stop is not None and self.replay_stop.is_set():
            self.root.after(3000, self.root.destroy)
            return
        self.root.after(250, self._aggiorna)

    def _disegna(self, s: dict):
        self.l_fase.config(text=f"{s['fase'].upper()} · {mmss(s['elapsed'])} / {s['target']}:00 · manuale {s['passi_fatti']}/{s['passi_tot']}",
                           fg=COL[s["fase_colore"]])
        pz = s.get("passo")
        self.l_obiet.config(text=(f"> {pz[1]}: {pz[2]}"[:80] if pz else s["obiettivo"]))
        # barra tempo di parola
        self.bar.delete("all")
        w = self.bar.winfo_width() or 400
        r = s["ratio"] if s["talk_tot"] > 0 else 0.5
        col = COL[s["ratio_colore"]]
        self.bar.create_rectangle(0, 0, w * r, 20, fill=col, width=0)
        if s["talk_tot"] > 0:
            self.bar.create_text(8, 10, anchor="w", fill="black" if s["ratio_colore"] != "grigio" else "white",
                                 font=("Segoe UI Semibold", 9), text=f"Tu {r:.0%}")
            self.bar.create_text(w - 8, 10, anchor="e", fill=FG, font=("Segoe UI", 9), text=f"Lead {1 - r:.0%}")
        m = s["monologo"]
        self.l_mono.config(text=f"Monologo {mmss(m)}" if m >= 5 else "", fg=COL[s["monologo_colore"]])
        self.l_check.config(text="   ".join(("☑ " if ok else "☐ ") + label for _id, label, ok in s["checklist"]))
        a, b = s["alarm"], s["banner"]
        if b:
            self.l_alarm.config(text=b, bg=COL["verde"], fg="black")
        elif a:
            self.l_alarm.config(text=a.testo, bg=COL["rosso"], fg="white")
        else:
            self.l_alarm.config(text="", bg=BG)
        sg = s["suggerimento"]
        if sg:
            self.l_sugg.config(text=sg.testo, fg=FG)
        else:
            self.l_sugg.config(text="", fg=FG)

    def run(self, auto_close_when=None):
        self._no_activate()
        self._hotkeys()
        self.root.after(100, self._aggiorna)
        self.root.mainloop()
        try:
            import keyboard
            keyboard.unhook_all()
        except Exception:  # noqa: BLE001
            pass
