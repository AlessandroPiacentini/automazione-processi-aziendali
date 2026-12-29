"""Modello di FASCICOLO coerente: una persona + una pratica, con dati che si 'parlano'
tra documenti e rispettano le regole CQS (rata<=1/5, cumulo<=2/5, durata<=120m, quota vitale)."""
import random, datetime as dt
from faker import Faker
from ids import gen_cf, gen_iban

COMUNI = ["Milano","Roma","Napoli","Torino","Bologna","Firenze","Bari","Palermo",
          "Genova","Verona","Padova","Brescia","Catania","Cagliari","Lecce"]
ENTI_ID = ["Comune di {c}","Questura di {c}"]
CCNL = ["Commercio Terziario","Metalmeccanici Industria","Studi Professionali","Edilizia Industria","Chimici"]
QUALIFICHE = ["Impiegato","Operaio specializzato","Quadro","Impiegato amministrativo"]
DATORI = ["Alfa Manifatture S.p.A.","Beta Servizi S.r.l.","Gamma Logistica S.p.A.",
          "Delta Costruzioni S.r.l.","Omega Retail S.p.A."]
ENTI_PUBBLICI = ["Ministero dell'Istruzione","Ministero dell'Interno","Agenzia delle Entrate",
                 "Ministero della Difesa","Comune di {c}"]
CAT_PENSIONE = [("VO","Pensione di vecchiaia"),("VA","Pensione anticipata"),("IN","Assegno ordinario di invalidità")]
FINANZIARIE = ["Pitagora S.p.A.","IBL Banca S.p.A.","Prestitalia S.p.A.","Compass Banca S.p.A.","Dynamica Retail S.p.A."]
COMPAGNIE = ["AXA Assicurazioni S.p.A.","Generali Italia S.p.A.","Poste Vita S.p.A.","Cardif Assurance Vie"]
INTERMEDIARI = ["Mediazione Creditizia GE.CO. S.r.l.","Finpoint Mediazione S.r.l.","CQS Broker Italia S.r.l."]

def eur(x): return round(float(x), 2)

def _rata_from_importo(importo, durata, tan):
    i = tan/100/12
    if i == 0: return importo/durata
    return importo * i / (1 - (1+i)**(-durata))

def _importo_from_rata(rata, durata, tan):
    i = tan/100/12
    if i == 0: return rata*durata
    return rata * (1 - (1+i)**(-durata)) / i

def genera_fascicolo(rng, faker, platea, variante="pulito"):
    sesso = rng.choice(["M","F"])
    if sesso == "M":
        nome, cognome = faker.first_name_male(), faker.last_name()
    else:
        nome, cognome = faker.first_name_female(), faker.last_name()
    luogo = rng.choice(COMUNI)
    residenza = rng.choice(COMUNI)
    if platea == "pensionato":
        eta = rng.randint(66, 82)
    else:
        eta = rng.randint(30, 60)
    anno_n = 2026 - eta
    data_nascita = dt.date(anno_n, rng.randint(1,12), rng.randint(1,28))
    cf = gen_cf(cognome, nome, sesso, data_nascita.isoformat(), luogo)
    iban = gen_iban(rng)
    num_doc = f"CA{rng.randint(10000,99999)}{rng.choice('ABCDEFGH')}{rng.randint(10,99)}"
    rilascio = dt.date(2020, rng.randint(1,12), rng.randint(1,28))
    scadenza = dt.date(rilascio.year+10, rilascio.month, rilascio.day)

    p = {
        "meta": {"platea": platea, "variante": variante},
        "anagrafica": {
            "Nome": nome, "Cognome": cognome, "Sesso": sesso,
            "DataNascita": data_nascita.isoformat(), "LuogoNascita": luogo,
            "Cittadinanza": "Italiana", "CodiceFiscale": cf,
            "NumeroDocumento": num_doc, "DataRilascio": rilascio.isoformat(),
            "DataScadenza": scadenza.isoformat(),
            "EnteRilascio": rng.choice(ENTI_ID).format(c=residenza),
            "Indirizzo": f"{faker.street_name()}, {rng.randint(1,180)}",
            "Cap": faker.postcode(), "Comune": residenza,
            "Iban": iban,
            "NumeroTesseraSanitaria": f"80380800{rng.randint(10**8,10**9-1)}",
        },
    }

    # --- retribuzione / pensione ---
    if platea == "privato":
        netto = eur(rng.randint(1350, 2300))
        lordo_mese = eur(netto * rng.uniform(1.32, 1.42))
        inps = eur(lordo_mese * 0.0919)
        irpef = eur(lordo_mese - inps - netto)
        mensilita = rng.choice([13, 14])
        ral = eur(lordo_mese * mensilita)
        tfr = eur(ral / 13.5 * rng.uniform(1, 6))
        p["lavoro"] = {
            "RagioneSocialeDatore": rng.choice(DATORI),
            "PartitaIvaDatore": f"{rng.randint(10**10,10**11-1)}",
            "MatricolaInps": f"{rng.randint(10**8,10**9-1)}",
            "MatricolaLavoratore": f"{rng.randint(1000,99999)}",
            "DataAssunzione": dt.date(2026-rng.randint(2,25), rng.randint(1,12), rng.randint(1,28)).isoformat(),
            "Qualifica": rng.choice(QUALIFICHE), "Livello": rng.choice(["3","4","5","6","Q1"]),
            "Ccnl": rng.choice(CCNL), "TipoContratto": "Tempo indeterminato",
            "FormaGiuridica": "S.p.A.", "NumeroDipendenti": rng.randint(60, 3000),
            "NettoMensile": netto, "RetribuzioneLordaMese": lordo_mese,
            "TrattenuteInps": inps, "TrattenuteIrpef": irpef,
            "NumeroMensilita": mensilita, "RetribuzioneLordaAnnua": ral, "TfrMaturato": tfr,
        }
        netto_rif = netto
    elif platea == "statale":
        netto = eur(rng.randint(1500, 2500))
        lordo_mese = eur(netto * rng.uniform(1.30, 1.40))
        mensilita = 13
        ral = eur(lordo_mese * mensilita)
        tfr = eur(ral / 13.5 * rng.uniform(1, 6))
        p["lavoro"] = {
            "Ente": rng.choice(ENTI_PUBBLICI).format(c=residenza),
            "StatoGiuridico": "Ruolo - tempo indeterminato",
            "Anzianita": f"{rng.randint(2,30)} anni",
            "Inquadramento": rng.choice(["Area II F3","Area III F1","Docente","Funzionario"]),
            "NettoMensile": netto, "RetribuzioneLordaMese": lordo_mese,
            "NumeroMensilita": mensilita, "RetribuzioneLordaAnnua": ral, "TfrMaturato": tfr,
            "DataAssunzione": dt.date(2026-rng.randint(3,30), rng.randint(1,12), rng.randint(1,28)).isoformat(),
        }
        netto_rif = netto
    else:  # pensionato
        lordo = eur(rng.randint(1100, 2100))
        irpef = eur(lordo * rng.uniform(0.10, 0.20))
        netto = eur(lordo - irpef)
        cat = rng.choice(CAT_PENSIONE)
        p["pensione"] = {
            "NumeroPensione": f"{rng.randint(10**7,10**8-1)}",
            "CategoriaPensione": f"{cat[0]} - {cat[1]}",
            "Decorrenza": dt.date(2026-rng.randint(1,15), rng.randint(1,12), 1).isoformat(),
            "ImportoLordoMensile": lordo, "NettoMensile": netto,
            "Tredicesima": lordo, "RitenuteIrpef": irpef,
            "Detrazioni": eur(rng.uniform(40, 120)),
        }
        netto_rif = netto

    # --- quota cedibile e pratica (rispetta 1/5, salvo varianti) ---
    quota_max = eur(netto_rif / 5)
    gia_impegnata = 0.0
    if variante == "quota-satura":
        gia_impegnata = quota_max  # residua ~0
    elif rng.random() < 0.25:
        gia_impegnata = eur(quota_max * rng.uniform(0.2, 0.5))
    quota_residua = eur(quota_max - gia_impegnata)

    durata = rng.choice([84, 96, 108, 120])
    tan = eur(rng.uniform(4.5, 8.9))
    taeg = eur(tan + rng.uniform(1.2, 3.5))
    # rata target: appena sotto la quota residua (o pari al max per quota-satura -> impossibile)
    if variante == "quota-satura":
        rata = eur(quota_max * rng.uniform(0.6, 0.9))  # richiesta che NON entra nella residua 0
    else:
        rata = eur(min(quota_residua, quota_max) * rng.uniform(0.82, 0.98))
    importo = eur(_importo_from_rata(rata, durata, tan))
    spese = eur(rng.uniform(150, 600))
    finanziaria = rng.choice(FINANZIARIE)
    p["pratica"] = {
        "Finanziatore": finanziaria, "Intermediario": rng.choice(INTERMEDIARI),
        "NumeroIscrizioneOam": f"M{rng.randint(100,999)}",
        "QuotaCedibileMax": quota_max, "QuotaGiaImpegnata": eur(gia_impegnata),
        "QuotaCedibileDisponibile": quota_residua,
        "ImportoRata": rata, "DurataMesi": durata, "NumeroRate": durata,
        "Tan": tan, "TaegIsc": taeg, "ImportoTotaleCredito": importo,
        "ImportoTotaleDovuto": eur(rata*durata), "Spese": spese,
        "CessioniODelegheInCorso": eur(gia_impegnata),
        "Compagnia": rng.choice(COMPAGNIE), "CapitaleAssicurato": importo,
        "Decorrenza": dt.date(2026, rng.randint(1,12), 1).isoformat(),
    }
    p["idoneo"] = quota_residua >= rata
    return p

if __name__ == "__main__":
    rng = random.Random(7); fk = Faker("it_IT"); Faker.seed(7)
    for pl in ["privato","statale","pensionato"]:
        f = genera_fascicolo(rng, fk, pl)
        a=f["anagrafica"]; pr=f["pratica"]
        print(f"{pl:10} {a['Nome']} {a['Cognome']} CF={a['CodiceFiscale']} "
              f"netto/quota={pr['QuotaCedibileMax']} rata={pr['ImportoRata']} "
              f"durata={pr['DurataMesi']} idoneo={f['idoneo']}")
    fq = genera_fascicolo(rng, fk, "privato", "quota-satura")
    print("quota-satura idoneo:", fq["idoneo"], "residua:", fq["pratica"]["QuotaCedibileDisponibile"])
