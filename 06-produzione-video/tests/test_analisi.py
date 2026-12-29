"""Analisi della trascrizione: frasi, marcatori, riprese ripetute, confronto con lo script."""
from geco import analisi as an


def parole(testo, passo=0.3, pause=None):
    out, t = [], 0.0
    for i, w in enumerate(testo.split()):
        t += (pause or {}).get(i, 0.0)
        out.append({"w": w, "n": an.norm(w), "s": round(t, 3), "e": round(t + passo, 3), "p": 0.9, "i": i})
        t += passo
    return out


def test_norm_toglie_accenti_e_punteggiatura():
    assert an.norm("Perché,") == "perche"


def test_frasi_divise_da_pause_e_punteggiatura():
    f = an.frasi(parole("ciao a tutti. oggi parliamo di prompt", pause={5: 1.0}))
    assert [x["testo"] for x in f] == ["ciao a tutti.", "oggi parliamo", "di prompt"]
    assert f[1]["pausa_dopo"] == 1.0


def test_silenzio_reale_divide_anche_se_le_parole_sono_attaccate():
    f = an.frasi(parole("prima frase seconda frase"), silenzi=[{"da": 0.4, "a": 0.8}])
    assert len(f) == 2


def test_marcatori_di_chi_registra():
    m = an.marcatori(parole("allora taglia questa parte blocco due si riparte"))
    assert [x["testo"] for x in m] == ["taglia", "blocco due"]


def test_ripresa_ripetuta_scarta_la_prima():
    w = parole("oggi vediamo come funziona. oggi vediamo come funziona davvero un agente.")
    r = an.riprese(an.frasi(w), w)
    assert len(r) == 1 and r[0]["scartare_frasi"] == [0]
    assert "davvero" in r[0]["ripresa_buona"]


def test_intercalari_e_parole_incerte():
    w = parole("ehm allora partiamo")
    w[2]["p"] = 0.2
    assert [x["testo"] for x in an.intercalari(w)] == ["ehm"]
    assert [x["testo"] for x in an.parole_incerte(w)] == ["partiamo"]


def test_confronto_con_lo_script():
    script = "Oggi parliamo di prompt. Ricordate sempre il contesto della domanda. Alla prossima lezione."
    r = an.confronto_script(parole("Oggi parliamo di prompt. Alla prossima lezione."), script)
    assert len(r["script_non_detto"]) == 1 and "contesto" in r["script_non_detto"][0]["script"]
    assert r["fuori_script"] == []
