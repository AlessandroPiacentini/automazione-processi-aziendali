# Postazione di montaggio: istruzioni per Claude

Questa cartella è insieme la postazione di montaggio e la memoria condivisa delle chat di Claude che ci lavorano. Più chat
lavorano in parallelo e nessuna ricorda le altre: quello che serve sapere sta in [`wiki/`](wiki/index.md).

## 1. Come iniziare

1. Leggi [`wiki/index.md`](wiki/index.md), il catalogo delle pagine.
2. Leggi `wiki/stato.md` (cosa è in corso, chi ci lavora, cosa è bloccato) e le ultime righe di `wiki/log.md`.
3. Prima di montare sono obbligatorie [`regole-montaggio`](wiki/montaggio/regole-montaggio.md) e [`problemi-noti`](wiki/motore/problemi-noti.md).
4. Prima di toccare file o lanciare job, prenota il lavoro in `wiki/stato.md`.

Se la wiki contraddice quello che c'è sul disco, ha ragione il disco: correggi la wiki e annotalo nel log.

## 2. Com'è organizzata la memoria

| Livello | Dove | Regola |
|---|---|---|
| Fonti grezze | script, trascrizioni, riprese | Si aggiungono, non si riscrivono |
| Wiki | `wiki/` | Pagine sintetiche e collegate: motore, regole, stato di ogni video |
| Schema | questo file | Cambia solo se cambia il modo di lavorare |

- `wiki/log.md` è un registro solo in aggiunta: `## [AAAA-MM-GG HH:MM] <chat> | <tipo> | <titolo>`, poi cosa, perché, esito, file toccati.
- `wiki/stato.md` è la pagina "adesso": prenotazioni, coda, cose in attesa di una persona, problemi aperti.
- Una pagina per argomento, date assolute, link relativi. Una pagina nuova va aggiunta all'indice.

`stato.md` e `log.md` si creano al primo utilizzo.

## 3. Protocollo fra più chat

Il worker esegue un job alla volta da una sola coda: le chat condividono macchina, GPU e cartelle.

**Prima.** Aggiungi in `wiki/stato.md` la riga `| chat | cosa | cartelle toccate | prefisso job | inizio |`. Se un'altra chat ha già
prenotato lo stesso progetto, non toccarlo.

**Durante.** Nomina i job con il tuo prefisso (`l15_render1.json`). Non spostare, rinominare o annullare job di altre chat. Guarda la coda
prima di accodare lavori lunghi. Non modificare `engine/` mentre è in esecuzione un job di un'altra chat.

**Alla fine.** Aggiorna le pagine toccate, scrivi nel log, togli la prenotazione. Se lasci un lavoro a metà, scrivi in `stato.md` dove sei
arrivato e cosa manca.

## 4. Regole

1. **Mai cancellare** file di chi registra senza un sì esplicito. In mancanza di permesso, sposta in `_to_delete/` e segnalalo.
2. Nessun video va in revisione senza controllo dei fotogrammi e del report di qualità.
3. Le versioni crescono sempre: `NOME_v1.mp4`, `NOME_v2.mp4`. In `3_da_rivedere/` resta solo l'ultima.
4. Quello che viene promesso a voce ("lo trovate in allegato") va segnalato, perché deve esistere davvero.
5. Un lavoro non registrato nella wiki, per le altre chat non esiste.

## 5. Cartelle

| Cartella | Contenuto |
|---|---|
| `1_da_montare/` | Riprese nuove (camera e registrazione dello schermo) |
| `2_in_lavorazione/<PROGETTO>/` | Un progetto per video: trascrizione, analisi, piano, grafiche, controlli |
| `3_da_rivedere/` | Video montati, in attesa dell'approvazione |
| `4_pronti/` | Video approvati |
| `engine/` | Motore Python |
| `motion/` | Grafiche animate |
| `jobs/{queue,running,done,failed,cancel}` | Coda del worker |
| `logs/` | Log del worker e di ogni job |
