"""13 template documento in forma reale. Ogni funzione riceve il fascicolo (dict di model.py)
e restituisce {tipo, html, ground_truth} con i nomi campo ESATTI di DocumentExtractionSchemas."""
from fmt import page, kv, euro, eurosign, datait, meseanno

# ---------------------------------------------------------------- 1. IDENTITA (CIE)
def doc_identita(f):
    a = f["anagrafica"]
    inner = f"""
    <div class="hdr-band navy row between">
      <div><div class="small">REPUBBLICA ITALIANA</div>
        <div class="doc-title" style="color:#fff">CARTA D'IDENTITÀ ELETTRONICA</div></div>
      <div class="small" style="text-align:right">C.I.E.<br>{a['NumeroDocumento']}</div>
    </div>
    <div style="display:flex; gap:16px; margin-top:14px;">
      <div style="width:110px;height:140px;border:1px solid #999;background:
        repeating-linear-gradient(45deg,#e9eef3,#e9eef3 6px,#dde5ec 6px,#dde5ec 12px);
        display:flex;align-items:flex-end;justify-content:center;font-size:8px;color:#889;">FOTO</div>
      <table style="flex:1">
        <tr><td class="k">Cognome / Surname</td><td class="v">{a['Cognome']}</td></tr>
        <tr><td class="k">Nome / Name</td><td class="v">{a['Nome']}</td></tr>
        <tr><td class="k">Sesso</td><td class="v">{a['Sesso']}</td>
            <td class="k">Cittadinanza</td><td class="v">{a['Cittadinanza']}</td></tr>
        <tr><td class="k">Luogo di nascita</td><td class="v">{a['LuogoNascita']}</td>
            <td class="k">Data di nascita</td><td class="v">{datait(a['DataNascita'])}</td></tr>
        <tr><td class="k">Codice fiscale</td><td class="v" colspan="3" style="letter-spacing:2px">{a['CodiceFiscale']}</td></tr>
      </table>
    </div>
    <hr class="hr">
    <div class="row between">
      {kv("Comune di rilascio", a['EnteRilascio'])}
      {kv("Data di rilascio", datait(a['DataRilascio']))}
      {kv("Data di scadenza", datait(a['DataScadenza']))}
    </div>
    <div style="margin-top:10px" class="row between">
      {kv("Residenza", a['Indirizzo'])}
      {kv("Comune", a['Comune'])}
      {kv("CAP", a['Cap'])}
    </div>
    <div class="xs" style="margin-top:40px">Documento conforme al Reg. (UE) 2019/1157. Zona a lettura ottica (MRZ) al retro.</div>
    <div class="small" style="margin-top:6px;font-family:monospace;letter-spacing:1px">
      IDITA{a['NumeroDocumento']}&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;<br>
      {a['DataNascita'].replace('-','')}&lt;{a['Sesso']}&lt;{a['DataScadenza'].replace('-','')}ITA&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;0<br>
      {a['Cognome'].upper()}&lt;&lt;{a['Nome'].upper()}&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;&lt;
    </div>"""
    gt = {"Nome":a['Nome'],"Cognome":a['Cognome'],"LuogoNascita":a['LuogoNascita'],
          "DataNascita":a['DataNascita'],"Sesso":a['Sesso'],"Cittadinanza":a['Cittadinanza'],
          "NumeroDocumento":a['NumeroDocumento'],"DataRilascio":a['DataRilascio'],
          "DataScadenza":a['DataScadenza'],"EnteRilascio":a['EnteRilascio'],"CodiceFiscale":a['CodiceFiscale']}
    return {"tipo":"DocumentoIdentita","html":page(inner),"ground_truth":gt}

# ---------------------------------------------------------------- 2. TESSERA CF
def doc_codice_fiscale(f):
    a = f["anagrafica"]
    inner = f"""
    <div class="hdr-band grey row between">
      <div class="doc-title" style="color:#fff">TESSERA SANITARIA · CODICE FISCALE</div>
      <div class="small" style="text-align:right">SERVIZIO SANITARIO NAZIONALE<br>REPUBBLICA ITALIANA</div>
    </div>
    <div style="margin-top:16px" class="box">
      <div class="k">Codice fiscale</div>
      <div style="font-size:22px;font-weight:bold;letter-spacing:4px">{a['CodiceFiscale']}</div>
    </div>
    <table style="margin-top:14px">
      <tr><td class="k">Cognome</td><td class="v">{a['Cognome']}</td>
          <td class="k">Nome</td><td class="v">{a['Nome']}</td></tr>
      <tr><td class="k">Luogo di nascita</td><td class="v">{a['LuogoNascita']} ({a['Comune'][:2].upper()})</td>
          <td class="k">Data di nascita</td><td class="v">{datait(a['DataNascita'])}</td></tr>
      <tr><td class="k">Sesso</td><td class="v">{a['Sesso']}</td>
          <td class="k">Scadenza tessera</td><td class="v">{datait(a['DataScadenza'])}</td></tr>
    </table>
    <div style="margin-top:20px" class="box small">
      <div class="k">Numero identificativo tessera (TEAM / retro)</div>
      <div style="font-family:monospace;font-size:13px;letter-spacing:2px">{a['NumeroTesseraSanitaria']}</div>
    </div>
    <div style="height:34px;margin-top:18px;background:repeating-linear-gradient(90deg,#222,#222 2px,#fff 2px,#fff 4px)"></div>
    <div class="xs" style="margin-top:4px">Banda magnetica — lato posteriore</div>"""
    gt = {"Nome":a['Nome'],"Cognome":a['Cognome'],"CodiceFiscale":a['CodiceFiscale'],
          "DataNascita":a['DataNascita'],"LuogoNascita":a['LuogoNascita'],
          "NumeroTesseraSanitaria":a['NumeroTesseraSanitaria']}
    return {"tipo":"CodiceFiscale","html":page(inner),"ground_truth":gt}

# ---------------------------------------------------------------- 3. BUSTA PAGA (con falsi amici del netto)
def doc_busta_paga(f):
    a=f["anagrafica"]; l=f["lavoro"]; pr=f["pratica"]
    lordo=l['RetribuzioneLordaMese']; inps=l['TrattenuteInps']; irpef=l['TrattenuteIrpef']
    netto=l['NettoMensile']
    imponibile_irpef = round(lordo - inps, 2)   # FALSO AMICO 1
    totale_competenze = lordo
    totale_trattenute = round(inps + irpef, 2)
    cessione = pr['CessioniODelegheInCorso'] if f["meta"]["variante"]!="pulito" or pr['CessioniODelegheInCorso']>0 else 0.0
    periodo = meseanno(pr['Decorrenza'])
    voci = [
        ("Retribuzione base", euro(round(lordo*0.72,2)), ""),
        ("Contingenza / EDR", euro(round(lordo*0.18,2)), ""),
        ("Superminimo", euro(round(lordo*0.10,2)), ""),
        ("Contributi INPS c/dipendente", "", euro(inps)),
        ("Ritenuta IRPEF", "", euro(irpef)),
    ]
    if cessione>0:
        voci.append(("Cessione del quinto (trattenuta)", "", euro(cessione)))
        totale_trattenute = round(totale_trattenute + cessione, 2)
        netto = round(netto - cessione, 2)
    righe = "".join(f"<tr><td>{d}</td><td style='text-align:right'>{c}</td><td style='text-align:right'>{t}</td></tr>" for d,c,t in voci)
    inner = f"""
    <div class="row between">
      <div><div class="b" style="font-size:13px">{l['RagioneSocialeDatore']}</div>
        <div class="xs">P.IVA {l['PartitaIvaDatore']} · Matr. INPS {l['MatricolaInps']} · CCNL {l['Ccnl']}</div></div>
      <div class="small" style="text-align:right"><span class="b">CEDOLINO PAGA</span><br>Periodo: {periodo}</div>
    </div>
    <hr class="hr">
    <table class="grid small">
      <tr><td class="k">Dipendente</td><td>{a['Cognome']} {a['Nome']}</td>
          <td class="k">Codice fiscale</td><td>{a['CodiceFiscale']}</td></tr>
      <tr><td class="k">Matricola</td><td>{l['MatricolaLavoratore']}</td>
          <td class="k">Data assunzione</td><td>{datait(l['DataAssunzione'])}</td></tr>
      <tr><td class="k">Qualifica</td><td>{l['Qualifica']} · Liv. {l['Livello']}</td>
          <td class="k">Tipo contratto</td><td>{l['TipoContratto']}</td></tr>
    </table>
    <table class="grid" style="margin-top:10px">
      <tr class="tot"><th style="text-align:left">Descrizione</th><th style="text-align:right">Competenze</th><th style="text-align:right">Trattenute</th></tr>
      {righe}
      <tr class="tot"><td>TOTALE COMPETENZE / TRATTENUTE</td><td style="text-align:right">{euro(totale_competenze)}</td><td style="text-align:right">{euro(totale_trattenute)}</td></tr>
    </table>
    <table style="margin-top:12px" class="grid">
      <tr><td class="k">Imponibile previdenziale</td><td style="text-align:right">{euro(lordo)}</td>
          <td class="k">Imponibile IRPEF</td><td style="text-align:right">{euro(imponibile_irpef)}</td></tr>
      <tr><td class="k">TFR maturato nel periodo</td><td style="text-align:right">{euro(round(l['TfrMaturato']/ (12*max(1,(2026-int(l['DataAssunzione'][:4])))),2))}</td>
          <td class="k">TFR maturato complessivo</td><td style="text-align:right">{euro(l['TfrMaturato'])}</td></tr>
    </table>
    <div style="margin-top:14px" class="row between">
      <div class="box" style="width:48%">
        <div class="k">Netto in busta / a pagare</div>
        <div style="font-size:20px;font-weight:bold;color:#0a3d62">{eurosign(netto)}</div>
      </div>
      <div class="box small" style="width:48%">
        <div class="k">Cessioni/deleghe in corso</div>
        <div class="v">{eurosign(cessione)}</div>
        <div class="xs" style="margin-top:4px">Quota cedibile residua (1/5): {eurosign(round(a_netto(f)/5 - cessione,2))}</div>
      </div>
    </div>
    <div class="note" style="margin-top:20px">Documento generato ai sensi del D.Lgs. 152/1997. I valori 'Imponibile previdenziale',
    'Imponibile IRPEF' e 'Netto a pagare' sono grandezze distinte: la cessione del quinto è calcolata sul netto mensile.</div>"""
    gt = {"RagioneSocialeDatore":l['RagioneSocialeDatore'],"PartitaIvaDatore":l['PartitaIvaDatore'],
          "MatricolaInps":l['MatricolaInps'],"CodiceFiscale":a['CodiceFiscale'],
          "MatricolaLavoratore":l['MatricolaLavoratore'],"DataAssunzione":l['DataAssunzione'],
          "Qualifica":l['Qualifica'],"Livello":l['Livello'],"Ccnl":l['Ccnl'],
          "TipoContratto":l['TipoContratto'],"PeriodoCompetenza":periodo,
          "RetribuzioneLorda":lordo,"NettoMensile":netto,"TrattenuteInps":inps,
          "TrattenuteIrpef":irpef,"CessioniODelegheInCorso":cessione,"TfrMaturato":l['TfrMaturato']}
    return {"tipo":"BustaPaga","html":page(inner),"ground_truth":gt}

def a_netto(f):
    for k in ("lavoro","pensione"):
        if k in f: return f[k]["NettoMensile"]
    return 0

# ---------------------------------------------------------------- 4. CERTIFICATO STIPENDIO E QUOTA CEDIBILE
def doc_certificato_stipendio(f):
    a=f["anagrafica"]; l=f["lavoro"]; pr=f["pratica"]
    anni = 2026-int(l['DataAssunzione'][:4])
    inner = f"""
    <div class="hdr-band row between">
      <div class="doc-title" style="color:#fff">CERTIFICATO DI STIPENDIO E QUOTA CEDIBILE</div>
      <div class="small" style="text-align:right">Art. 52 e 53 DPR 180/1950<br>Rilasciato al datore di lavoro</div>
    </div>
    <div style="margin-top:12px" class="box small">
      <div class="b">{l['RagioneSocialeDatore']}</div>
      <div class="xs">Forma giuridica: {l['FormaGiuridica']} · P.IVA {l['PartitaIvaDatore']} ·
      Dipendenti: {l['NumeroDipendenti']} · Anzianità azienda: {anni+3} anni</div>
    </div>
    <table class="grid" style="margin-top:12px">
      <tr><td class="k">Dipendente</td><td>{a['Cognome']} {a['Nome']} — CF {a['CodiceFiscale']}</td></tr>
      <tr><td class="k">Matricola</td><td>{l['MatricolaLavoratore']}</td></tr>
      <tr><td class="k">Data assunzione</td><td>{datait(l['DataAssunzione'])} (anzianità {anni} anni)</td></tr>
      <tr><td class="k">Tipo contratto</td><td>{l['TipoContratto']}</td></tr>
      <tr><td class="k">Qualifica / CCNL</td><td>{l['Qualifica']} — {l['Ccnl']}</td></tr>
      <tr><td class="k">Numero mensilità</td><td>{l['NumeroMensilita']}</td></tr>
    </table>
    <table class="grid" style="margin-top:12px">
      <tr class="tot"><td colspan="2">DATI RETRIBUTIVI E DISPONIBILITÀ ALLA CESSIONE</td></tr>
      <tr><td class="k">Retribuzione netta mensile</td><td style="text-align:right" class="b">{eurosign(l['NettoMensile'])}</td></tr>
      <tr><td class="k">Retribuzione lorda annua</td><td style="text-align:right">{eurosign(l['RetribuzioneLordaAnnua'])}</td></tr>
      <tr><td class="k">Quota cedibile disponibile (1/5)</td><td style="text-align:right" class="b">{eurosign(pr['QuotaCedibileDisponibile'])}</td></tr>
      <tr><td class="k">Quota già impegnata</td><td style="text-align:right">{eurosign(pr['QuotaGiaImpegnata'])}</td></tr>
      <tr><td class="k">Cessioni/deleghe in corso</td><td style="text-align:right">{eurosign(pr['CessioniODelegheInCorso'])}</td></tr>
      <tr><td class="k">TFR maturato</td><td style="text-align:right">{eurosign(l['TfrMaturato'])}</td></tr>
    </table>
    <div class="note" style="margin-top:12px">Il datore di lavoro si impegna ad effettuare la trattenuta della rata di cessione
    del quinto sullo stipendio netto del dipendente e a versarla all'istituto cessionario, ai sensi del DPR 180/1950 e vincolo del TFR a garanzia.</div>
    <div class="sig">Il Legale Rappresentante</div>
    <div class="xs">Luogo e data: {a['Comune']}, {datait(pr['Decorrenza'])}</div>
    <div class="stamp" style="right:40px;bottom:60px">DITTA · TIMBRO</div>"""
    gt = {"RagioneSocialeDatore":l['RagioneSocialeDatore'],"PartitaIvaDatore":l['PartitaIvaDatore'],
          "FormaGiuridica":l['FormaGiuridica'],"NumeroDipendenti":l['NumeroDipendenti'],
          "AnzianitaAzienda":f"{anni+3} anni","MatricolaLavoratore":l['MatricolaLavoratore'],
          "DataAssunzione":l['DataAssunzione'],"TipoContratto":l['TipoContratto'],
          "Qualifica":l['Qualifica'],"Ccnl":l['Ccnl'],"NettoMensile":l['NettoMensile'],
          "NumeroMensilita":l['NumeroMensilita'],"RetribuzioneLordaAnnua":l['RetribuzioneLordaAnnua'],
          "QuotaCedibileDisponibile":pr['QuotaCedibileDisponibile'],"QuotaGiaImpegnata":pr['QuotaGiaImpegnata'],
          "CessioniODelegheInCorso":pr['CessioniODelegheInCorso'],"TfrMaturato":l['TfrMaturato'],
          "ImpegnoDatoreTrattenute":"Sì, impegno a trattenere e versare"}
    return {"tipo":"CertificatoStipendioQuotaCedibile","html":page(inner),"ground_truth":gt}

# ---------------------------------------------------------------- 5. CERTIFICAZIONE UNICA
def doc_cu(f):
    a=f["anagrafica"]
    is_pens = "pensione" in f
    if is_pens:
        p=f["pensione"]; reddito=round(p['ImportoLordoMensile']*13,2); irpef=round(p['RitenuteIrpef']*13,2)
        cat=p['CategoriaPensione']
    else:
        l=f["lavoro"]; reddito=l['RetribuzioneLordaAnnua']; irpef=round(l.get('TrattenuteIrpef',0)*13,2); cat=""
    sost = f"CF{a['CodiceFiscale'][:11]}00" if False else f"01{a['CodiceFiscale'][2:11]}0"
    imponibile_prev=round(reddito,2); contributi=round(reddito*0.0919,2)
    addiz=round(irpef*0.08,2); giorni=365
    inner = f"""
    <div class="row between">
      <div class="b" style="font-size:13px">Agenzia delle Entrate</div>
      <div class="b" style="font-size:15px">CERTIFICAZIONE UNICA 2026</div>
    </div>
    <div class="xs">Redditi 2025 — art. 4 DPR 322/1998</div>
    <hr class="hr">
    <table class="grid small">
      <tr><td class="k">Cod. fiscale sostituto d'imposta</td><td>{sost}</td>
          <td class="k">Cod. fiscale percipiente</td><td class="b">{a['CodiceFiscale']}</td></tr>
      <tr><td class="k">Cognome e nome</td><td colspan="3">{a['Cognome']} {a['Nome']}</td></tr>
    </table>
    <div class="hdr-band green small" style="margin-top:10px">DATI FISCALI — LAVORO DIPENDENTE, PENSIONE E ASSIMILATI</div>
    <table class="grid small">
      <tr><td>1 — Redditi lavoro dipendente/pensione (tempo indeterminato)</td><td style="text-align:right" class="b">{euro(reddito if not is_pens else 0)}</td></tr>
      <tr><td>2 — Redditi lavoro dipendente (tempo determinato)</td><td style="text-align:right">0,00</td></tr>
      <tr><td>3 — Redditi di pensione</td><td style="text-align:right" class="b">{euro(reddito if is_pens else 0)}</td></tr>
      <tr><td>6 — Numero giorni detrazioni lav./pens.</td><td style="text-align:right">{giorni}</td></tr>
      <tr><td>21 — Ritenute IRPEF</td><td style="text-align:right" class="b">{euro(irpef)}</td></tr>
      <tr><td>22 — Addizionale regionale</td><td style="text-align:right">{euro(addiz)}</td></tr>
    </table>
    <div class="hdr-band green small" style="margin-top:10px">DATI PREVIDENZIALI E ASSISTENZIALI INPS</div>
    <table class="grid small">
      <tr><td>Imponibile previdenziale</td><td style="text-align:right">{euro(imponibile_prev)}</td></tr>
      <tr><td>Contributi a carico lavoratore</td><td style="text-align:right">{euro(contributi)}</td></tr>
      <tr><td>TFR, altre indennità</td><td style="text-align:right">{euro(f.get('lavoro',{}).get('TfrMaturato',0) if not is_pens else 0)}</td></tr>
      {"<tr><td>Categoria pensione</td><td style='text-align:right'>"+cat+"</td></tr>" if is_pens else ""}
    </table>"""
    gt = {"CodiceFiscaleSostituto":sost,"CodiceFiscale":a['CodiceFiscale'],
          "RedditoLavoroDipendenteIndeterminato": (0 if is_pens else reddito),
          "RedditoLavoroDipendenteDeterminato":0,"GiorniDetrazioni":giorni,
          "RitenuteIrpef":irpef,"Addizionali":addiz,"ImponibilePrevidenziale":imponibile_prev,
          "ContributiPrevidenziali":contributi,
          "TfrAltreIndennita": (0 if is_pens else f.get('lavoro',{}).get('TfrMaturato',0)),
          "CategoriaPensione": (cat if is_pens else ""),
          "RedditoPensione": (reddito if is_pens else 0)}
    return {"tipo":"CertificazioneUnica","html":page(inner),"ground_truth":gt}

# ---------------------------------------------------------------- 6. OBIS/M (cedolino pensione INPS)
def doc_obism(f):
    a=f["anagrafica"]; p=f["pensione"]; pr=f["pratica"]
    quota_ced = round(p['NettoMensile']/5,2)
    quota_pign = round(p['NettoMensile']/5,2)
    cess = pr['CessioniODelegheInCorso']
    inner = f"""
    <div class="hdr-band row between">
      <div><div class="small">ISTITUTO NAZIONALE PREVIDENZA SOCIALE</div>
        <div class="doc-title" style="color:#fff">OBIS/M — CERTIFICAZIONE PENSIONE</div></div>
      <div class="small" style="text-align:right">Anno 2026<br>Sede INPS di {a['Comune']}</div>
    </div>
    <table class="grid small" style="margin-top:12px">
      <tr><td class="k">Titolare</td><td>{a['Cognome']} {a['Nome']}</td>
          <td class="k">Codice fiscale</td><td class="b">{a['CodiceFiscale']}</td></tr>
      <tr><td class="k">Numero pensione</td><td>{p['NumeroPensione']}</td>
          <td class="k">Categoria</td><td>{p['CategoriaPensione']}</td></tr>
      <tr><td class="k">Decorrenza</td><td>{datait(p['Decorrenza'])}</td>
          <td class="k">Modalità pagamento</td><td>Accredito su IBAN</td></tr>
    </table>
    <div class="hdr-band navy small" style="margin-top:10px">IMPORTI MENSILI</div>
    <table class="grid small">
      <tr><td>Importo lordo mensile</td><td style="text-align:right" class="b">{eurosign(p['ImportoLordoMensile'])}</td></tr>
      <tr><td>Ritenute IRPEF</td><td style="text-align:right">{eurosign(p['RitenuteIrpef'])}</td></tr>
      <tr><td>Addizionali regionali/comunali</td><td style="text-align:right">{eurosign(round(p['RitenuteIrpef']*0.09,2))}</td></tr>
      <tr><td>Detrazioni d'imposta</td><td style="text-align:right">{eurosign(p['Detrazioni'])}</td></tr>
      <tr class="tot"><td>NETTO MENSILE (rateo)</td><td style="text-align:right">{eurosign(p['NettoMensile'])}</td></tr>
      <tr><td>Tredicesima mensilità</td><td style="text-align:right">{eurosign(p['Tredicesima'])}</td></tr>
    </table>
    <div class="hdr-band maroon small" style="margin-top:10px">CEDIBILITÀ (art. 1241 e ss.)</div>
    <table class="grid small">
      <tr><td>Quota cedibile (1/5 del netto)</td><td style="text-align:right" class="b">{eurosign(quota_ced)}</td></tr>
      <tr><td>Quota pignorabile</td><td style="text-align:right">{eurosign(quota_pign)}</td></tr>
      <tr><td>Cessioni/deleghe già in corso</td><td style="text-align:right">{eurosign(cess)}</td></tr>
      <tr><td>Trattamento minimo garantito (quota vitale)</td><td style="text-align:right">{eurosign(603.40)}</td></tr>
    </table>"""
    gt = {"CodiceFiscale":a['CodiceFiscale'],"NumeroPensione":p['NumeroPensione'],
          "CategoriaPensione":p['CategoriaPensione'],"Decorrenza":p['Decorrenza'],
          "ImportoLordoMensile":p['ImportoLordoMensile'],"NettoMensile":p['NettoMensile'],
          "Tredicesima":p['Tredicesima'],"RitenuteIrpef":p['RitenuteIrpef'],
          "Addizionali":round(p['RitenuteIrpef']*0.09,2),"Detrazioni":p['Detrazioni'],
          "QuotaCedibile":quota_ced,"QuotaPignorabile":quota_pign,"CessioniODelegheInCorso":cess}
    return {"tipo":"ObisM","html":page(inner),"ground_truth":gt}

# ---------------------------------------------------------------- 7. COMUNICAZIONE CEDIBILITA INPS
def doc_comunicazione_cedibilita(f):
    a=f["anagrafica"]; p=f["pensione"]; pr=f["pratica"]
    quota_ced=round(p['NettoMensile']/5,2)
    inner = f"""
    <div class="hdr-band navy row between">
      <div><div class="small">INPS — Direzione Provinciale di {a['Comune']}</div>
        <div class="doc-title" style="color:#fff">COMUNICAZIONE DI CEDIBILITÀ DELLA PENSIONE</div></div>
      <div class="small" style="text-align:right">Prot. {p['NumeroPensione']}/CED<br>{datait(pr['Decorrenza'])}</div>
    </div>
    <div style="margin-top:14px" class="small">
      Si comunica, ai fini della stipula di un contratto di cessione del quinto della pensione,
      la quota mensile cedibile del trattamento pensionistico intestato a:
    </div>
    <table class="grid small" style="margin-top:10px">
      <tr><td class="k">Titolare</td><td>{a['Cognome']} {a['Nome']}</td>
          <td class="k">Codice fiscale</td><td class="b">{a['CodiceFiscale']}</td></tr>
      <tr><td class="k">Numero pensione</td><td>{p['NumeroPensione']}</td>
          <td class="k">Categoria</td><td>{p['CategoriaPensione']}</td></tr>
      <tr><td class="k">Decorrenza</td><td>{datait(p['Decorrenza'])}</td>
          <td class="k">Netto mensile</td><td class="b">{eurosign(p['NettoMensile'])}</td></tr>
    </table>
    <div class="box" style="margin-top:14px">
      <div class="row between">
        <div>{kv("Quota cedibile mensile (1/5)", eurosign(quota_ced))}</div>
        <div>{kv("Cessioni in corso", eurosign(pr['CessioniODelegheInCorso']))}</div>
        <div>{kv("Quota residua disponibile", eurosign(round(quota_ced-pr['CessioniODelegheInCorso'],2)))}</div>
      </div>
    </div>
    <div class="note" style="margin-top:14px">La presente comunicazione ha validità 60 giorni. La quota cedibile è determinata nel
    limite di un quinto della pensione al netto delle ritenute, fermo il trattamento minimo garantito.</div>
    <div class="stamp" style="right:60px;bottom:80px">INPS</div>"""
    gt = {"CodiceFiscale":a['CodiceFiscale'],"NumeroPensione":p['NumeroPensione'],
          "CategoriaPensione":p['CategoriaPensione'],"Decorrenza":p['Decorrenza'],
          "ImportoLordoMensile":p['ImportoLordoMensile'],"NettoMensile":p['NettoMensile'],
          "Tredicesima":p['Tredicesima'],"RitenuteIrpef":p['RitenuteIrpef'],
          "Addizionali":round(p['RitenuteIrpef']*0.09,2),"Detrazioni":p['Detrazioni'],
          "QuotaCedibile":quota_ced,"QuotaPignorabile":quota_ced,
          "CessioniODelegheInCorso":pr['CessioniODelegheInCorso']}
    return {"tipo":"ComunicazioneCedibilitaInps","html":page(inner),"ground_truth":gt}

# ---------------------------------------------------------------- 8. ALLEGATO B1 / NoiPA
def doc_allegato_b1(f):
    a=f["anagrafica"]; l=f["lavoro"]; pr=f["pratica"]
    inner = f"""
    <div class="hdr-band navy row between">
      <div><div class="small">MINISTERO DELL'ECONOMIA E DELLE FINANZE — NoiPA</div>
        <div class="doc-title" style="color:#fff">ALLEGATO B1 — COMUNICAZIONE DI CEDIBILITÀ</div></div>
      <div class="small" style="text-align:right">Amministrazione: {l['Ente']}<br>{datait(pr['Decorrenza'])}</div>
    </div>
    <table class="grid small" style="margin-top:12px">
      <tr><td class="k">Dipendente</td><td>{a['Cognome']} {a['Nome']}</td>
          <td class="k">Codice fiscale</td><td class="b">{a['CodiceFiscale']}</td></tr>
      <tr><td class="k">Stato giuridico</td><td>{l['StatoGiuridico']}</td>
          <td class="k">Anzianità servizio</td><td>{l['Anzianita']}</td></tr>
      <tr><td class="k">Inquadramento</td><td colspan="3">{l['Inquadramento']}</td></tr>
    </table>
    <div class="hdr-band small" style="margin-top:10px">DATI DEL FINANZIAMENTO RICHIESTO</div>
    <table class="grid small">
      <tr><td>Società finanziaria (cessionario)</td><td style="text-align:right" class="b">{pr['Finanziatore']}</td></tr>
      <tr><td>Importo finanziamento</td><td style="text-align:right">{eurosign(pr['ImportoTotaleCredito'])}</td></tr>
      <tr><td>Durata</td><td style="text-align:right">{pr['DurataMesi']} mesi</td></tr>
      <tr><td>Importo rata mensile</td><td style="text-align:right" class="b">{eurosign(pr['ImportoRata'])}</td></tr>
    </table>
    <div class="hdr-band maroon small" style="margin-top:10px">QUOTA CEDIBILE ATTESTATA</div>
    <table class="grid small">
      <tr><td>Quota cedibile mensile (1/5 stipendio netto)</td><td style="text-align:right" class="b">{eurosign(pr['QuotaCedibileDisponibile'])}</td></tr>
      <tr><td>Cessioni/deleghe già in corso</td><td style="text-align:right">{eurosign(pr['CessioniODelegheInCorso'])}</td></tr>
      <tr><td>Validità comunicazione</td><td style="text-align:right">60 giorni</td></tr>
    </table>
    <div class="stamp" style="right:60px;bottom:90px">NoiPA · MEF</div>"""
    gt = {"RagioneSocialeFinanziaria":pr['Finanziatore'],"ImportoFinanziamento":pr['ImportoTotaleCredito'],
          "DurataMesi":pr['DurataMesi'],"ImportoRata":pr['ImportoRata'],"CodiceFiscale":a['CodiceFiscale'],
          "StatoGiuridico":l['StatoGiuridico'],"Anzianita":l['Anzianita'],"Inquadramento":l['Inquadramento'],
          "CessioniODelegheInCorso":pr['CessioniODelegheInCorso'],
          "QuotaCedibileAttestata":pr['QuotaCedibileDisponibile'],"ValiditaGiorni":60}
    return {"tipo":"AllegatoB1Noipa","html":page(inner),"ground_truth":gt}

# ---------------------------------------------------------------- 9. ATTO DI CESSIONE + BENESTARE
def doc_atto_cessione(f):
    a=f["anagrafica"]; pr=f["pratica"]
    atc = f["lavoro"].get("Ente") if "lavoro" in f and f["lavoro"].get("Ente") else \
          (f["lavoro"]["RagioneSocialeDatore"] if "lavoro" in f else "INPS")
    protocollo=f"CQS/{pr['NumeroIscrizioneOam']}/{a['CodiceFiscale'][:6]}"
    rif=f"CTR-{pr['DurataMesi']}-{a['CodiceFiscale'][-4:]}"
    inner = f"""
    <div class="hdr-band maroon row between">
      <div class="doc-title" style="color:#fff">ATTO DI CESSIONE DEL QUINTO E BENESTARE</div>
      <div class="small" style="text-align:right">Prot. {protocollo}<br>{datait(pr['Decorrenza'])}</div>
    </div>
    <div class="small" style="margin-top:12px">
      Il/La sottoscritto/a <b>{a['Cognome']} {a['Nome']}</b> (CF {a['CodiceFiscale']}), cedente,
      cede a <b>{pr['Finanziatore']}</b> (cessionario) la quota di un quinto delle proprie competenze,
      per l'estinzione del finanziamento in oggetto.
    </div>
    <table class="grid small" style="margin-top:10px">
      <tr><td class="k">Cedente</td><td>{a['Cognome']} {a['Nome']} — CF {a['CodiceFiscale']}</td></tr>
      <tr><td class="k">Amministrazione terza ceduta (ATC)</td><td class="b">{atc}</td></tr>
      <tr><td class="k">Riferimento contratto</td><td>{rif}</td></tr>
      <tr><td class="k">Importo rata ceduta</td><td class="b">{eurosign(pr['ImportoRata'])}</td></tr>
      <tr><td class="k">Numero rate</td><td>{pr['NumeroRate']}</td></tr>
      <tr><td class="k">Decorrenza trattenuta</td><td>{datait(pr['Decorrenza'])}</td></tr>
      <tr><td class="k">IBAN accredito cessionario</td><td>{a['Iban']}</td></tr>
    </table>
    <div class="hdr-band green small" style="margin-top:12px">BENESTARE DELL'AMMINISTRAZIONE TERZA CEDUTA</div>
    <div class="small box">L'Amministrazione/Datore {atc} conferma la presa d'atto della cessione e si impegna ad
      operare la trattenuta mensile di {eurosign(pr['ImportoRata'])} e a versarla al cessionario.</div>
    <div class="sig">Firma del cedente &nbsp;&nbsp;&nbsp;&nbsp; Firma per benestare ATC</div>
    <div class="xs">Data firma: {datait(pr['Decorrenza'])}</div>"""
    gt = {"IdentitaCedente":f"{a['Cognome']} {a['Nome']} ({a['CodiceFiscale']})","IdentitaAtc":atc,
          "RiferimentoContratto":rif,"ImportoRataCeduta":pr['ImportoRata'],"NumeroRate":pr['NumeroRate'],
          "Decorrenza":pr['Decorrenza'],"Iban":a['Iban'],"Protocollo":protocollo,"DataFirma":pr['Decorrenza']}
    return {"tipo":"AttoCessioneBenestare","html":page(inner),"ground_truth":gt}

# ---------------------------------------------------------------- 10. POLIZZA VITA/IMPIEGO
def doc_polizza(f):
    a=f["anagrafica"]; pr=f["pratica"]
    premio=round(pr['ImportoTotaleCredito']*0.04,2)
    # Punto 3 (ORDINE-LAVORO-PRODOTTO-CQS.md, 31 agosto 2026): la durata della COPERTURA e la durata
    # del FINANZIAMENTO sono due fatti diversi (una polizza puo' coprire meno del piano) - prima
    # condividevano lo stesso valore pr['DurataMesi'] per costruzione, mai un caso indipendente.
    # DurataCoperturaMesi (se presente) sovrascrive solo per i fascicoli che la dichiarano apposta -
    # invariato per ogni altro fascicolo (fallback sullo stesso pr['DurataMesi'] di sempre).
    durata_copertura = pr.get('DurataCoperturaMesi', pr['DurataMesi'])
    inner = f"""
    <div class="hdr-band green row between">
      <div><div class="doc-title" style="color:#fff">POLIZZA ASSICURATIVA VITA / IMPIEGO</div>
        <div class="small">A garanzia del finanziamento CQS</div></div>
      <div class="small" style="text-align:right">{pr['Compagnia']}<br>Polizza n. {pr['NumeroIscrizioneOam']}-{a['CodiceFiscale'][-5:]}</div>
    </div>
    <table class="grid small" style="margin-top:12px">
      <tr><td class="k">Compagnia</td><td class="b">{pr['Compagnia']}</td></tr>
      <tr><td class="k">Contraente</td><td>{pr['Finanziatore']}</td></tr>
      <tr><td class="k">Assicurato</td><td class="b">{a['Cognome']} {a['Nome']} — CF {a['CodiceFiscale']}</td></tr>
      <tr><td class="k">Coperture</td><td>Premorienza (caso morte) e Rischio impiego (perdita del posto di lavoro)</td></tr>
      <tr><td class="k">Capitale assicurato</td><td class="b">{eurosign(pr['CapitaleAssicurato'])}</td></tr>
      <tr><td class="k">Durata copertura</td><td>{durata_copertura} mesi</td></tr>
      <tr><td class="k">Premio unico</td><td>{eurosign(premio)}</td></tr>
      <tr><td class="k">Ripartizione premio</td><td>Vita 60% — Impiego 40%</td></tr>
      <tr><td class="k">Beneficiario</td><td>{pr['Finanziatore']} (fino a concorrenza del debito residuo)</td></tr>
    </table>
    <div class="note" style="margin-top:12px">Polizza obbligatoria per legge per la copertura del rischio vita; la copertura impiego
    è richiesta per i dipendenti. In caso di sinistro il capitale è liquidato al cessionario a estinzione del debito residuo.</div>"""
    gt = {"Compagnia":pr['Compagnia'],"Contraente":pr['Finanziatore'],
          "Assicurato":f"{a['Cognome']} {a['Nome']} ({a['CodiceFiscale']})",
          "Coperture":"Premorienza e Rischio impiego","CapitaleAssicurato":pr['CapitaleAssicurato'],
          "DurataCoperturaMesi":durata_copertura,"Premio":premio,"RipartizionePremio":"Vita 60% - Impiego 40%",
          "Beneficiario":pr['Finanziatore']}
    return {"tipo":"PolizzaVitaImpiego","html":page(inner),"ground_truth":gt}

# ---------------------------------------------------------------- 11. ESTRATTO CONTO
def doc_estratto_conto(f):
    a=f["anagrafica"]; netto=a_netto(f); pr=f["pratica"]
    saldo=round(netto*2.4,2); altre=round(pr['CessioniODelegheInCorso'],2)
    banca=pr['Finanziatore'].split()[0]
    inner = f"""
    <div class="hdr-band row between">
      <div class="doc-title" style="color:#fff">ESTRATTO CONTO — RENDICONTO PERIODICO</div>
      <div class="small" style="text-align:right">Banca {banca} · Filiale di {a['Comune']}</div>
    </div>
    <table class="grid small" style="margin-top:12px">
      <tr><td class="k">Intestatario</td><td class="b">{a['Cognome']} {a['Nome']}</td>
          <td class="k">Codice fiscale</td><td>{a['CodiceFiscale']}</td></tr>
      <tr><td class="k">IBAN</td><td colspan="3" class="b" style="letter-spacing:1px">{a['Iban']}</td></tr>
      <tr><td class="k">Saldo contabile</td><td>{eurosign(saldo)}</td>
          <td class="k">Saldo disponibile</td><td>{eurosign(round(saldo-120,2))}</td></tr>
    </table>
    <div class="hdr-band navy small" style="margin-top:10px">MOVIMENTI RICORRENTI</div>
    <table class="grid small">
      <tr class="tot"><th style="text-align:left">Data</th><th style="text-align:left">Descrizione</th><th style="text-align:right">Importo</th></tr>
      <tr><td>27/{pr['Decorrenza'][5:7]}/{pr['Decorrenza'][:4]}</td><td>Accredito {'pensione INPS' if 'pensione' in f else 'stipendio'}</td><td style="text-align:right" class="b">+{euro(netto)}</td></tr>
      <tr><td>05/{pr['Decorrenza'][5:7]}/{pr['Decorrenza'][:4]}</td><td>Addebito rata finanziamento in corso</td><td style="text-align:right">{('-'+euro(altre)) if altre>0 else '0,00'}</td></tr>
      <tr><td>15/{pr['Decorrenza'][5:7]}/{pr['Decorrenza'][:4]}</td><td>Utenze / RID</td><td style="text-align:right">-142,30</td></tr>
    </table>"""
    gt = {"Intestatario":f"{a['Cognome']} {a['Nome']}","CodiceFiscale":a['CodiceFiscale'],
          "Iban":a['Iban'],"Saldo":saldo,"AccreditoRicorrente":netto,"AddebitiAltreRate":altre}
    return {"tipo":"EstrattoConto","html":page(inner),"ground_truth":gt}

# ---------------------------------------------------------------- 12. SECCI / CONTRATTO + PIANO
def doc_secci(f):
    a=f["anagrafica"]; pr=f["pratica"]
    scad = f"{pr['DurataMesi']//12} anni e {pr['DurataMesi']%12} mesi"
    inner = f"""
    <div class="hdr-band navy row between">
      <div class="doc-title" style="color:#fff">SECCI — INFORMAZIONI EUROPEE DI BASE / CONTRATTO</div>
      <div class="small" style="text-align:right">Cessione del quinto<br>{datait(pr['Decorrenza'])}</div>
    </div>
    <table class="grid small" style="margin-top:12px">
      <tr><td class="k">Finanziatore</td><td class="b">{pr['Finanziatore']}</td>
          <td class="k">Intermediario del credito</td><td>{pr['Intermediario']}</td></tr>
      <tr><td class="k">Iscrizione OAM</td><td>{pr['NumeroIscrizioneOam']}</td>
          <td class="k">Cliente</td><td>{a['Cognome']} {a['Nome']} — {a['CodiceFiscale']}</td></tr>
    </table>
    <div class="hdr-band small" style="margin-top:10px">CARATTERISTICHE DEL CREDITO</div>
    <table class="grid small">
      <tr><td>Importo totale del credito</td><td style="text-align:right" class="b">{eurosign(pr['ImportoTotaleCredito'])}</td></tr>
      <tr><td>Importo totale dovuto dal consumatore</td><td style="text-align:right">{eurosign(pr['ImportoTotaleDovuto'])}</td></tr>
      <tr><td>TAN (tasso annuo nominale)</td><td style="text-align:right" class="b">{euro(pr['Tan'])} %</td></tr>
      <tr><td>TAEG / ISC</td><td style="text-align:right" class="b">{euro(pr['TaegIsc'])} %</td></tr>
      <tr><td>Numero rate</td><td style="text-align:right">{pr['NumeroRate']}</td></tr>
      <tr><td>Importo della rata mensile</td><td style="text-align:right" class="b">{eurosign(pr['ImportoRata'])}</td></tr>
      <tr><td>Durata</td><td style="text-align:right">{pr['DurataMesi']} mesi ({scad})</td></tr>
      <tr><td>Spese istruttoria e accessorie</td><td style="text-align:right">{eurosign(pr['Spese'])}</td></tr>
      <tr><td>Decorrenza / Scadenza</td><td style="text-align:right">{datait(pr['Decorrenza'])}</td></tr>
      <tr><td>IBAN erogazione</td><td style="text-align:right">{a['Iban']}</td></tr>
    </table>
    <div class="note" style="margin-top:10px">Estinzione anticipata: possibile in qualsiasi momento con rimborso delle quote di
    interessi e oneri non maturati, ai sensi dell'art. 125-sexies TUB. Il presente documento ha valore precontrattuale (SECCI).</div>"""
    gt = {"Finanziatore":pr['Finanziatore'],"Intermediario":pr['Intermediario'],
          "NumeroIscrizioneOam":pr['NumeroIscrizioneOam'],"ImportoTotaleCredito":pr['ImportoTotaleCredito'],
          "ImportoTotaleDovuto":pr['ImportoTotaleDovuto'],"Tan":pr['Tan'],"TaegIsc":pr['TaegIsc'],
          "NumeroRate":pr['NumeroRate'],"ImportoRata":pr['ImportoRata'],"DurataMesi":pr['DurataMesi'],
          "Decorrenza":pr['Decorrenza'],"Scadenza":None,"Spese":pr['Spese'],
          "CondizioniEstinzioneAnticipata":"Art. 125-sexies TUB, quote non maturate rimborsabili",
          "IbanErogazione":a['Iban']}
    return {"tipo":"Secci","html":page(inner),"ground_truth":gt}

# ---------------------------------------------------------------- registro per platea
RENDERERS = {
    "DocumentoIdentita":doc_identita, "CodiceFiscale":doc_codice_fiscale,
    "BustaPaga":doc_busta_paga, "CertificatoStipendioQuotaCedibile":doc_certificato_stipendio,
    "CertificazioneUnica":doc_cu, "ObisM":doc_obism,
    "ComunicazioneCedibilitaInps":doc_comunicazione_cedibilita, "AllegatoB1Noipa":doc_allegato_b1,
    "AttoCessioneBenestare":doc_atto_cessione, "PolizzaVitaImpiego":doc_polizza,
    "EstrattoConto":doc_estratto_conto, "Secci":doc_secci,
}
DOCS_PER_PLATEA = {
    "pensionato": ["DocumentoIdentita","CodiceFiscale","ObisM","ComunicazioneCedibilitaInps",
                   "CertificazioneUnica","EstrattoConto","Secci","AttoCessioneBenestare","PolizzaVitaImpiego"],
    "statale":    ["DocumentoIdentita","CodiceFiscale","AllegatoB1Noipa","CertificazioneUnica",
                   "EstrattoConto","Secci","AttoCessioneBenestare","PolizzaVitaImpiego"],
    "privato":    ["DocumentoIdentita","CodiceFiscale","BustaPaga","CertificatoStipendioQuotaCedibile",
                   "CertificazioneUnica","EstrattoConto","Secci","AttoCessioneBenestare","PolizzaVitaImpiego"],
}
