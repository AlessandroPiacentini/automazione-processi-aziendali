import pathlib
import sys

import pytest
import yaml

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from copilot.rules import ALESSANDRO, LEAD, RulesEngine, normalizza  # noqa: E402

CFG = yaml.safe_load((ROOT / "config.yaml").read_text(encoding="utf-8"))


@pytest.fixture
def r():
    e = RulesEngine(CFG)
    e.start(0.0)
    return e


def ids(out):
    return [getattr(x, "id", getattr(x, "classe", None)) for x in out]


def parla(r, speaker, t0, t1):
    t = t0
    while t < t1:
        r.on_vad(speaker, t, True)
        t += 512 / 16000


def test_normalizza_spazi_whisper():
    assert normalizza("tutta l 'agente costa 9 .99") == "tutta l'agente costa 9.99"


def test_monologo_rosso_a_75s(r):
    parla(r, ALESSANDRO, 100, 180)
    r.tick(180)
    assert r.monologo(180) >= 75
    assert r.alarm_visibile(180).id == "monologo"


def test_monologo_si_azzera_dopo_2s_lead(r):
    parla(r, ALESSANDRO, 100, 160)
    parla(r, LEAD, 160, 163)
    assert r.monologo(163) == 0.0
    parla(r, ALESSANDRO, 164, 170)
    assert 5 < r.monologo(170) < 7


def test_interiezione_lead_non_azzera(r):
    parla(r, ALESSANDRO, 100, 130)
    parla(r, LEAD, 130, 130.8)
    parla(r, ALESSANDRO, 131, 160)
    assert r.monologo(160) > 55


def test_stop_vendita(r):
    out = r.on_text(LEAD, 1800, 1812, "senti se decidessi per il sì le forme di pagamento come sono?")
    assert "segnale_acquisto" in ids(out)
    assert r.banner_visibile(1830) is not None
    assert r.banner_visibile(1800 + 13 + 61) is None


def test_promessa_guadagno_e_acconto_dopo_zero(r):
    out = r.on_text(ALESSANDRO, 4150, 4160, "30 giorni già ti sei ampiamente ripagato")
    assert "promessa_guadagno" in ids(out)
    r.on_text(LEAD, 3000, 3005, "guarda io zero, non ce li ho")
    out = r.on_text(ALESSANDRO, 3020, 3030, "possiamo fare un acconto")
    assert "acconto_dopo_zero" in ids(out)


def test_acconto_senza_zero_non_scatta(r):
    out = r.on_text(ALESSANDRO, 3020, 3030, "possiamo fare un acconto")
    assert ids(out) == []


def test_prezzo_prima_del_problema_poi_no(r):
    out = r.on_text(ALESSANDRO, 100, 110, "il corso costa 999 euro")
    assert "prezzo" in ids(out)
    r2 = RulesEngine(CFG)
    r2.start(0)
    r2.on_text(ALESSANDRO, 50, 60, "cosa succede se resti fermo sei mesi?")
    out = r2.on_text(ALESSANDRO, 100, 110, "il corso costa 999 euro")
    assert "prezzo" not in ids(out)


def test_mille_opere_non_e_un_prezzo(r):
    assert ids(r.on_text(ALESSANDRO, 10, 12, "poi posso fare mille opere")) == []


def test_checklist(r):
    r.on_text(ALESSANDRO, 1, 2, "riassumendo, il tuo problema è il tempo")
    r.on_text(ALESSANDRO, 3, 4, "quanto puoi investire al mese?")
    done = {cid: ok for cid, _l, ok in r.snapshot(5)["checklist"]}
    assert done == {"costo": False, "riepilogo": True, "budget": True, "impegno": False}


def test_parrucchiere_seconda_volta(r):
    assert ids(r.on_text(ALESSANDRO, 1, 2, "pensa a un parrucchiere")) == []
    assert "parrucchiere" in ids(r.on_text(ALESSANDRO, 3, 4, "il parrucchiere ha le prenotazioni"))


def test_obiezione_budget_con_cooldown(r):
    assert ids(r.on_text(LEAD, 1, 2, "non ho i soldi adesso")) == ["budget"]
    assert ids(r.on_text(LEAD, 5, 6, "costa troppo")) == []
    assert ids(r.on_text(LEAD, 60, 61, "costa troppo")) == ["budget"]


def test_fasi_e_sforamento(r):
    assert r.fase(60)[0] == "Apertura"
    assert r.fase(10 * 60)[0] == "Scavo"
    assert r.fase(25 * 60)[0] == "Offerta"
    r.tick(51 * 60)
    assert r.alarm_visibile(51 * 60).id == "sforamento"


def test_talk_ratio_colori(r):
    parla(r, ALESSANDRO, 0, 40)
    parla(r, LEAD, 40, 70)
    assert r.talk_ratio_colore() == "rosso"


def test_monologo_dopo_reset_non_si_spezza_per_rumore(r):
    # regressione: lead_run non azzerato all'inizio del nuovo turno -> ogni blip del lead tagliava il monologo
    parla(r, ALESSANDRO, 10, 20)
    parla(r, LEAD, 20, 23)        # reset del turno
    parla(r, ALESSANDRO, 24, 60)
    parla(r, LEAD, 60, 60.3)      # blip
    parla(r, ALESSANDRO, 60.5, 110)
    assert r.monologo(110) > 80


def test_coach_valida_json():
    from copilot.coach import valida
    assert valida('{"suggerimento":"Fai una domanda","perche":"parli troppo","priorita":"alta"}')["priorita"] == "alta"
    assert valida('testo {"suggerimento":"x y","priorita":"bassa"} fine')["suggerimento"] == "x y"
    assert valida("non json") is None
    assert valida('{"suggerimento":"x","priorita":"urgentissima"}') is None
    assert valida('{"foo":1}') is None
    lungo = " ".join(["parola"] * 40)
    assert len(valida('{"suggerimento":"%s","perche":"","priorita":"media"}' % lungo)["suggerimento"].split()) == 20


def test_segmenter_taglio_morbido_e_chiusura():
    import numpy as np
    from copilot.segmenter import FRAME, ChannelSegmenter

    class FakeVad:
        def __init__(self, probs): self.probs, self.i = probs, 0
        def prob(self, f):
            p = self.probs[self.i]; self.i += 1; return p
        def reset(self): pass

    # 20 s di parlato con una micro-pausa a 9 s, poi 1 s di silenzio
    n_speech, n_sil = int(20 * 16000 / FRAME), int(1 * 16000 / FRAME)
    probs = [0.9] * n_speech + [0.0] * n_sil
    for i in range(int(9 * 16000 / FRAME), int(9 * 16000 / FRAME) + 3):
        probs[i] = 0.05
    seg = ChannelSegmenter("ALESSANDRO", CFG, FakeVad(probs))
    out = []
    for i in range(len(probs)):
        _sp, s = seg.process(np.ones(FRAME, dtype="float32") * 0.1, i * FRAME / 16000)
        if s: out.append(s)
    assert len(out) >= 2
    assert all(s.t_end - s.t_start <= 12.5 for s in out)
    assert abs(out[0].t_end - 9.0) < 0.3            # tagliato nella pausa, non a 12 s netti
    assert abs(sum(s.t_end - s.t_start for s in out) - 21) < 1.5   # niente audio perso


def test_replay_parse_tempo():
    from copilot.replay import parse_tempo
    assert parse_tempo("21:30") == 1290 and parse_tempo("1:02:03") == 3723 and parse_tempo(None) is None
def test_acconto_a_conto(r):
    r.on_text(LEAD, 3000, 3005, 'oggi proprio zero')
    assert 'acconto_dopo_zero' in ids(r.on_text(ALESSANDRO, 3020, 3030, 'basta un a conto minimo'))



def test_manuale_prossimo_passo_in_ordine(r):
    assert r.prossimo_passo()[0] == "regole"
    r.on_text(ALESSANDRO, 1, 5, "Ti spiego come funziona: ti faccio qualche domanda e sei libero di dire no")
    assert r.prossimo_passo()[0] == "motivo"
    r.on_text(ALESSANDRO, 6, 9, "Cosa ti ha spinto a iscriverti al webinar?")
    r.on_text(ALESSANDRO, 10, 14, "Da 1 a 10 quanto sei soddisfatto? Perché un 5?")   # salta 'tentativi'
    assert r.prossimo_passo()[0] == "tentativi"
    assert r.snapshot(20)["passi_fatti"] == 3


def test_manuale_acquisto_porta_al_pagamento(r):
    r.on_text(LEAD, 100, 105, "scusa come si paga?")
    assert r.prossimo_passo()[0] == "pagamento"


def test_coach_affinita_al_manuale():
    from copilot.coach import _affine
    dom = "Cosa ti blocca, concretamente, dall'arrivarci da solo?"
    assert _affine("Cosa ti blocca concretamente dal farlo da solo?", dom)
    assert not _affine("Sei pronto a partire con il corso?", dom)


def test_manuale_leve_non_scatta_su_altre_cose(r):
    r.on_text(ALESSANDRO, 1, 5, "ci sono le altre cose fondamentali del corso")
    assert "leve" not in r.passi_fatti
    r.on_text(ALESSANDRO, 6, 9, "dimmi 3 cose che non devono mancare")
    assert "leve" in r.passi_fatti
