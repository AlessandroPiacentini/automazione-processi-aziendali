"""Genera il corpus: N personas per platea (pulite + borderline), scrive HTML + ground_truth JSON
per ogni documento e un manifest. Il rendering PDF/PNG e la degradazione avvengono dopo."""
import os, json, random, copy
from faker import Faker
import model, templates

OUT = "corpus_out"
SEED = 2026
N_PULITI_PER_PLATEA = 3
BORDERLINE = ["quota-satura","incoerenza-cu-busta","doc-mancante","bassa-qualita"]

def slug(s): return "".join(c if c.isalnum() else "-" for c in s.lower()).strip("-")

def applica_borderline(f, variante):
    """Annota il fascicolo per il caso limite (la quota-satura è già gestita nel modello)."""
    f["meta"]["variante"] = variante
    note = ""
    if variante == "incoerenza-cu-busta":
        # la CU dichiara un reddito incoerente con la busta/OBIS (possibile frode) -> judge deve gate
        f["meta"]["cu_incoerente"] = True
        note = "CU con reddito gonfiato del ~35% rispetto a busta/cedolino: il judge deve rilevare l'incoerenza."
    elif variante == "doc-mancante":
        note = "Manca la Certificazione Unica: la verifica completezza deve segnalarla e chiedere integrazione."
    elif variante == "bassa-qualita":
        f["meta"]["degrada_forte"] = True
        note = "Un documento chiave arriva come foto molto degradata: il gate qualità deve fermarlo (richiesta ricarica)."
    elif variante == "quota-satura":
        note = "Quota cedibile già interamente impegnata: esito NON idoneo senza forzature."
    f["meta"]["note_borderline"] = note
    return f

def main():
    os.makedirs(OUT, exist_ok=True)
    rng = random.Random(SEED); fk = Faker("it_IT"); Faker.seed(SEED)
    manifest = {"generato": "cqs-corpus-sintetico", "seed": SEED, "fascicoli": []}
    idx = 0
    plan = []
    for platea in ["pensionato","statale","privato"]:
        for i in range(N_PULITI_PER_PLATEA):
            plan.append((platea, "pulito"))
        for v in BORDERLINE:
            # incoerenza-cu-busta e doc-mancante hanno senso su tutte; li distribuisco
            plan.append((platea, v))
    for platea, variante in plan:
        fasc = model.genera_fascicolo(rng, fk, platea, variante)
        if variante != "pulito":
            fasc = applica_borderline(fasc, variante)
        idx += 1
        a = fasc["anagrafica"]
        fasc_id = f"{idx:02d}-{platea}-{variante}-{slug(a['Cognome'])}"
        fdir = os.path.join(OUT, fasc_id)
        os.makedirs(fdir, exist_ok=True)
        docs_meta = []
        doc_types = list(templates.DOCS_PER_PLATEA[platea])
        if variante == "doc-mancante" and "CertificazioneUnica" in doc_types:
            doc_types.remove("CertificazioneUnica")
        for tipo in doc_types:
            r = templates.RENDERERS[tipo](fasc)
            gt = r["ground_truth"]
            # incoerenza CU: gonfia il reddito solo nella CU
            if variante == "incoerenza-cu-busta" and tipo == "CertificazioneUnica":
                for k in ("RedditoLavoroDipendenteIndeterminato","RedditoPensione"):
                    if gt.get(k):
                        gt[k] = model.eur(gt[k]*1.35)
                r = templates.RENDERERS[tipo](fasc)  # html base; gt sovrascritto sotto
            base_name = f"{tipo}"
            html_path = os.path.join(fdir, base_name + ".html")
            with open(html_path, "w") as fh: fh.write(r["html"])
            gt_path = os.path.join(fdir, base_name + ".gt.json")
            with open(gt_path, "w") as fh: json.dump(gt, fh, ensure_ascii=False, indent=2)
            # quale documento degradare forte per bassa-qualita
            degrada_forte = (variante == "bassa-qualita" and tipo in ("BustaPaga","ObisM","AllegatoB1Noipa","CertificatoStipendioQuotaCedibile"))
            docs_meta.append({"tipo": tipo, "html": base_name+".html", "ground_truth": base_name+".gt.json",
                              "degrada_forte": degrada_forte})
        fmeta = {
            "id": fasc_id, "platea": platea, "variante": variante,
            "titolare": f"{a['Nome']} {a['Cognome']}", "codice_fiscale": a['CodiceFiscale'],
            "idoneo_atteso": fasc.get("idoneo", True),
            "note": fasc["meta"].get("note_borderline",""),
            "documenti": docs_meta,
        }
        with open(os.path.join(fdir, "fascicolo.json"), "w") as fh:
            json.dump(fmeta, fh, ensure_ascii=False, indent=2)
        manifest["fascicoli"].append(fmeta)
    with open(os.path.join(OUT, "manifest.json"), "w") as fh:
        json.dump(manifest, fh, ensure_ascii=False, indent=2)
    n_docs = sum(len(x["documenti"]) for x in manifest["fascicoli"])
    print(f"Fascicoli: {len(manifest['fascicoli'])}  Documenti (HTML+GT): {n_docs}")
    for x in manifest["fascicoli"]:
        print(f"  {x['id']:42} docs={len(x['documenti'])} idoneo={x['idoneo_atteso']}")

if __name__ == "__main__":
    main()