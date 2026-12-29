"""Prepara un collaudo v3: stessi contenuti di un piano già approvato, ma bordi calcolati dal motore v3.

Uso: python engine/v3/collaudo.py PROGETTO_COLLAUDO PIANO_VECCHIO.json [--togli-fissi tagli.json] --tipo verticale|lezione
Scrive in PROGETTO_COLLAUDO: intervalli.json, bordi.json, parole.json (tempi allineati, per i sottotitoli) e il piano
nuovo (verticale2.json | montaggio.json) con SOLO camera: niente grafiche, intro/outro (si collauda l'audio ai tagli).
Poi: render (verticale2.py | render.py) e qc.py sul file prodotto.
"""
import argparse
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import bordi as B
import comune as C
import da_segmenti as D


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("progetto"); ap.add_argument("piano_vecchio")
    ap.add_argument("--tipo", choices=["verticale", "lezione"], required=True)
    ap.add_argument("--togli-fissi")
    ap.add_argument("--completo", action="store_true", help="lezione: piano COMPLETO (grafiche, intro, outro) in montaggio_b.json")
    ap.add_argument("--uscita", help="file di uscita del piano completo (default _collaudo_v3/<nome>_v3b.mp4)")
    ap.add_argument("--espandi-bordi", action="store_true", help="include le parole attaccate ai bordi degli intervalli")
    a = ap.parse_args()
    prj = C.percorso_progetto(a.progetto)
    asc = C.carica_json(prj / "ascolto.json")
    vecchio = C.carica_json(C.percorso_progetto(a.piano_vecchio))
    togli = [tuple(x) for x in C.carica_json(C.percorso_progetto(a.togli_fissi)).get("tagli_fissi", [])] if a.togli_fissi else []
    iv = D.intervalli_da_tempi(asc["parole"], [(s["in"], s["out"]) for s in vecchio["segmenti"]], togli)
    if a.espandi_bordi:
        iv = D.espandi_bordi_attaccati(asc["parole"], iv, togli)
    C.salva_json(iv, prj / "intervalli.json")
    res = B.costruisci(asc, iv)
    C.salva_json(res, prj / "bordi.json")
    # parole.json per i sottotitoli (formato dei progetti esistenti)
    C.salva_json([{"w": w["w"], "n": w["w"].lower(), "s": w["s"], "e": w["e"], "p": w["conf"], "i": w["i"]} for w in asc["parole"]],
                 prj / "parole.json")
    nome = prj.name
    base = {k: v for k, v in vecchio.items() if k in ("audio", "correzioni", "zoom_salti", "titolo", "evidenzia")}
    if a.tipo == "verticale":
        piano = {**base, "layout": "pieno", "segmenti": res["segmenti"], "uscita": f"2_in_lavorazione/_collaudo_v3/{nome}_v3.mp4"}
        piano["audio"] = vecchio.get("audio", {"pulizia": True, "lufs": -14})
        piano.setdefault("titolo", {"testo": "Collaudo motore v3", "evidenzia": [], "a_s": 2.5})
        piano["titolo"] = {"testo": vecchio.get("titolo", {}).get("testo", "Collaudo"), "evidenzia": ["token"], "a_s": vecchio.get("titolo", {}).get("a", 3.2)}
        C.salva_json(piano, prj / "verticale2.json")
    elif a.completo:
        # piano completo: tutto quello di montaggio.json (grafiche con tempi sorgente, intro, outro, sottotitoli, zoom, audio…)
        piano = {k: v for k, v in vecchio.items() if k != "segmenti"}
        piano["segmenti"] = res["segmenti"]
        piano["uscita"] = a.uscita or f"2_in_lavorazione/_collaudo_v3/{nome}_v3b.mp4"
        C.salva_json(piano, prj / "montaggio_b.json")
    else:
        piano = {**base, "segmenti": res["segmenti"], "uscita": f"2_in_lavorazione/_collaudo_v3/{nome}_v3.mp4",
                 "sottotitoli": {"impressi": False}}
        C.salva_json(piano, prj / "montaggio.json")
    n_fl = sum(1 for t in res["tagli"] if t["flag"])
    print(f"{len(iv)} intervalli, {len(res['segmenti'])} segmenti, {res['durata_montato']} s, {n_fl} tagli con flag, {len(res['avvisi'])} avvisi")


if __name__ == "__main__":
    main()
