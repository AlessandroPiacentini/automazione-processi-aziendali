# Corpus CQS sintetico — documenti in forma reale con ground truth

Corpus generato per **testare l'estrazione e le validazioni** del motore CQS di GECO.Omni su documenti
che hanno **forma reale** (layout, diciture e campi fedeli ai documenti veri). I **dati sono sintetici e
coerenti** — nessun dato personale reale — con **ground truth perfetta** per ogni campo.

## Perché sintetico
Non esistono (né possono esistere pubblicamente) dataset di documenti CQS italiani reali: sono dati
personali (GDPR). La generazione sintetica è l'unica strada lecita per coprire i layout italiani ed è la
più solida per certificare l'estrazione, perché la verità di ogni campo è nota per costruzione.

## Cosa contiene
- **25 fascicoli** su 3 platee (pensionato INPS, statale/NoiPA, dipendente privato), con più varianti
  ciascuna: 3 fascicoli "puliti" per platea, 4 casi borderline per platea (quota satura, incoerenza
  CU/busta, documento mancante, bassa qualità immagine) e 4 casi aggiuntivi per i dipendenti privati
  (datore, qualifica, anzianità/TFR, persona politicamente esposta).
- **215 documenti**, ognuno in 5 formati + ground truth:
  - `.html` — sorgente del documento
  - `.pdf` — documento nativo pulito
  - `.png` — render base (intermedio, non incluso nel pacchetto)
  - `.scan.jpg` — versione "scansione/fotocopia" (rumore, sbavature, leggero skew) — Augraphy
  - `.foto.jpg` — versione "foto smartphone" (prospettiva, luce non uniforme, sfocatura) — Augraphy
  - `.gt.json` — ground truth con i **nomi campo esatti** di `DocumentExtractionSchemas`

## Tipi di documento coperti (13)
Documento d'identità (CIE), tessera codice fiscale, busta paga, certificato di stipendio e quota cedibile,
Certificazione Unica (CU), OBIS/M, comunicazione di cedibilità INPS, Allegato B1/NoiPA, atto di cessione +
benestare, polizza vita/impiego, estratto conto, SECCI/contratto + piano.

## Documenti per platea
- **Pensionato INPS**: identità · CF · OBIS/M · comunicazione cedibilità · CU · estratto conto · SECCI · atto cessione · polizza
- **Statale / NoiPA**: identità · CF · Allegato B1 · CU · estratto conto · SECCI · atto cessione · polizza
- **Dipendente privato**: identità · CF · busta paga · certificato stipendio · CU · estratto conto · SECCI · atto cessione · polizza

## Coerenza tra documenti (ciò che il riscontro cross-documento verifica)
Dentro ogni fascicolo i documenti "si parlano": stesso Codice Fiscale ovunque, stesso netto tra busta e
certificato (o tra OBIS/M e CU), stesso IBAN tra estratto conto / atto di cessione / erogazione, stessi
rata/durata/TAN/TAEG tra SECCI / Allegato B1 / atto di cessione, quota cedibile pari a 1/5 del netto.

## Il "quale netto" (busta paga)
Ogni busta paga espone di proposito i **falsi amici**: *Imponibile previdenziale* e *Imponibile IRPEF*
sono valori diversi dal *Netto in busta / a pagare*. La ground truth marca come `NettoMensile` **solo** il
netto a pagare: serve a verificare che lo schema di estrazione non prenda il valore sbagliato.

## Casi borderline (devono innescare i blocchi)
- `quota-satura` → quota cedibile già impegnata: esito **non idoneo** senza forzature.
- `incoerenza-cu-busta` → la CU dichiara un reddito ~35% più alto di busta/cedolino: il controllo di coerenza deve
  rilevarla. Nel motore attuale è un confronto deterministico, non il giudice LLM.
- `doc-mancante` → manca la CU: la **verifica completezza** deve segnalarla e chiedere integrazione.
- `bassa-qualita` → un documento chiave arriva come foto molto degradata (skew ~9° + sfocatura): il
  controllo di qualità deve fermarlo con "richiesta di ricarica". Le applicazioni attuali non leggono le
  immagini e le rifiutano tutte; il controllo di qualità esiste nel codice ma non è collegato.

## Struttura file
```
manifest.json                      # indice di tutti i fascicoli e documenti
<NN>-<platea>-<variante>-<cognome>/
    fascicolo.json                 # metadati del fascicolo (platea, variante, idoneità attesa, note)
    <TipoDocumento>.pdf|.scan.jpg|.foto.jpg|.html
    <TipoDocumento>.gt.json        # ground truth per quel documento
```

Il campo `tipo` in ogni `.gt.json` e nel manifest corrisponde al valore di `TipoDocumento` del dominio.
