"""Converte i segmenti (secondi) di un piano approvato in intervalli di PAROLE da tenere, per il motore v3.

Uso: python engine/v3/da_segmenti.py PROGETTO piano.json [--chiave segmenti] [--togli-fissi tagli.json] [--scrivi intervalli.json]
Una parola è tenuta se il suo centro cade in un segmento del piano (e non in un `tagli_fissi` di tagli.json).
"""
import argparse
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import bordi as B
import comune as C


VIETATE = {"taglia", "tagliala", "blocco", "rifacciamo", "rifaccio", "scusate", "scusa"}


def _n(w):
    return "".join(c for c in w.lower() if c.isalnum())


def intervalli_da_tempi(parole, tieni, togli=()):
    idx = []
    for k, w in enumerate(parole):
        # parole di servizio ("Blocco 3", "taglia"…) non si tengono mai, né il numero che segue "Blocco"
        if _n(w["w"]) in VIETATE or (k > 0 and _n(parole[k - 1]["w"]) in ("blocco", "idea") and _n(w["w"]).isdigit()):
            continue
        c = (w["s"] + w["e"]) / 2
        d = max(w["e"] - w["s"], 1e-3)

        def dentro(rr):  # centro nel tratto, oppure almeno il 30% della parola (i vecchi piani tagliavano le code)
            return any(a <= c <= b or (min(w["e"], b) - max(w["s"], a)) >= 0.3 * d for a, b in rr)
        if dentro(tieni) and not any(a <= c <= b for a, b in togli):
            idx.append(w["i"])
    return B.unisci_intervalli([[i, i] for i in idx])


def espandi_bordi_attaccati(parole, iv, togli=(), gap=0.12):
    """Un vecchio piano a tempi taglia spesso a metà della prima o dell'ultima parola ("In|questa lezione"). Ai bordi di
    ogni intervallo si includono le parole attaccate (pausa ≤ `gap`) che non siano vietate né in `togli`."""
    def scartata(w):
        c = (w["s"] + w["e"]) / 2
        return _n(w["w"]) in VIETATE or any(a <= c <= b for a, b in togli)
    out = []
    for a, b in iv:
        while a > 0 and not scartata(parole[a - 1]) and parole[a]["s"] - parole[a - 1]["e"] <= gap                 and parole[a - 1]["e"] <= parole[a]["s"] + 0.02:
            a -= 1
        while b + 1 < len(parole) and not scartata(parole[b + 1]) and parole[b + 1]["s"] - parole[b]["e"] <= gap                 and parole[b + 1]["s"] >= parole[b]["e"] - 0.02:
            b += 1
        out.append([a, b])
    return B.unisci_intervalli(out)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("progetto"); ap.add_argument("piano")
    ap.add_argument("--chiave", default="segmenti")
    ap.add_argument("--togli-fissi")
    ap.add_argument("--scrivi")
    a = ap.parse_args()
    prj = C.percorso_progetto(a.progetto)
    asc = C.carica_json(prj / "ascolto.json")
    piano = C.carica_json(C.percorso_progetto(a.piano))
    tieni = [(s["in"], s["out"]) for s in piano[a.chiave]]
    togli = [tuple(x) for x in C.carica_json(C.percorso_progetto(a.togli_fissi)).get("tagli_fissi", [])] if a.togli_fissi else []
    iv = intervalli_da_tempi(asc["parole"], tieni, togli)
    if a.scrivi:
        C.salva_json(iv, C.percorso_progetto(a.scrivi))
    print(len(iv), "intervalli,", sum(b - a + 1 for a, b in iv), "parole tenute su", len(asc["parole"]))


if __name__ == "__main__":
    main()
