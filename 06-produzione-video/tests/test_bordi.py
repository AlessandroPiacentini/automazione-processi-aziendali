"""Motore dei tagli su audio sintetico: parole = toni, pause = rumore di fondo."""
import numpy as np
import pytest
import soundfile as sf

import bordi as B
import comune as C
import latenza

SR = 16000
PAROLE = [("uno", 0.50, 0.90), ("due", 1.00, 1.40), ("tre", 2.40, 2.80), ("quattro", 2.90, 3.40), ("cinque", 4.40, 4.90)]


@pytest.fixture(params=["verticali", "lezioni"])
def ascolto(tmp_path, request):
    rng = np.random.default_rng(0)
    x = (0.0003 * rng.standard_normal(int(5.5 * SR))).astype(np.float32)
    for _, s, e in PAROLE:
        a, b = int(s * SR), int(e * SR)
        x[a:b] += 0.3 * np.sin(2 * np.pi * 150 * np.arange(b - a) / SR).astype(np.float32)
    wav = tmp_path / "a.wav"
    sf.write(wav, x, SR)
    db = C.profilo_db(x, SR)
    return {"profilo": request.param, "wav": str(wav), "t0": 0.0, "passo": 0.01, "rumore_db": C.rumore_db(db),
            "db": db.tolist(), "voiced": "".join(map(str, C.voiced_frames(x, SR))), "tratti": [],
            "parole": [{"i": i, "w": w, "s": s, "e": e, "s_whisper": s, "e_whisper": e, "conf": 0.9}
                       for i, (w, s, e) in enumerate(PAROLE)]}


def test_parole_tenute_intere_e_scartate_escluse(ascolto):
    seg = B.costruisci(ascolto, [[0, 1], [4, 4]])["segmenti"]
    for i in (0, 1, 4):
        _, s, e = PAROLE[i]
        assert any(x["in"] <= s + 0.01 and x["out"] >= e - 0.01 for x in seg), PAROLE[i]
    for i in (2, 3):
        _, s, e = PAROLE[i]
        assert all(x["out"] <= s + 0.001 or x["in"] >= e - 0.001 for x in seg), PAROLE[i]


def test_pausa_lunga_accorciata(ascolto):
    r = B.costruisci(ascolto, [[0, 4]])
    cfg = C.carica_config(ascolto["profilo"])
    seg = r["segmenti"]
    assert len(seg) == 3
    pausa = (seg[0]["out"] - PAROLE[1][2]) + (PAROLE[2][1] - seg[1]["in"])
    assert pausa <= cfg["pausa_max_qc_s"]
    assert r["durata_montato"] < PAROLE[-1][2] - PAROLE[0][1]


def test_segmenti_sulla_griglia_dei_fotogrammi(ascolto):
    for s in B.costruisci(ascolto, [[0, 1], [3, 4]])["segmenti"]:
        n = (s["out"] - s["in"]) * 30
        assert abs(n - round(n)) < 0.01, s


def test_tagli_nel_silenzio(ascolto):
    A = B.Ascolto(ascolto, C.carica_config(ascolto["profilo"]))
    for t in B.costruisci(ascolto, [[0, 1], [4, 4]])["tagli"]:
        assert t["flag"] is None
        assert t["db_prima"] < A.soglia_taglio and t["db_dopo"] < A.soglia_taglio, t


def test_profili_sovrascrivono_la_sezione_comune():
    v, l = C.carica_config("verticali"), C.carica_config("lezioni")
    assert (v["lufs"], l["lufs"]) == (-14, -16)
    assert l["bordi"]["cerca_taglio_quieto"] and l["bordi"]["fps_griglia"] == v["bordi"]["fps_griglia"]


def test_misura_ritardo_audio(tmp_path):
    """Ritardo di un segnale compresso e rumoroso, misurato con un errore sotto 1 ms."""
    rng = np.random.default_rng(1)
    t = np.arange(SR * 20) / SR
    env = (np.sin(2 * np.pi * 0.7 * t) > 0).astype(float) * (0.4 + 0.3 * np.sin(2 * np.pi * 3.1 * t))
    x = (env * np.sin(2 * np.pi * (180 + 60 * np.sin(2 * np.pi * 0.3 * t)) * t) + 0.05 * rng.standard_normal(len(t))).astype(np.float32)
    y = np.concatenate([np.zeros(int(0.030 * SR)), np.tanh(1.8 * x)]).astype(np.float32)
    sf.write(tmp_path / "x.wav", x, SR)
    sf.write(tmp_path / "y.wav", y, SR)
    assert abs(latenza.misura(tmp_path / "x.wav", tmp_path / "y.wav") - 0.030) < 0.001
