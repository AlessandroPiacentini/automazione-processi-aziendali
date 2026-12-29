# Automazione di processi aziendali

Sei sistemi software. Ognuno prende un lavoro ripetitivo e lo automatizza: i passaggi meccanici li fa il programma, le decisioni
importanti restano a una persona, e delle azioni resta traccia.

## Progetti

| | Progetto | Cosa fa | Stato |
|---|---|---|---|
| 1 | [**CRM Outreach**](01-crm-outreach/) | Contatti, invio email, lettura delle risposte, solleciti, statistiche | Online; invio in modalità di prova nella configurazione predefinita |
| 2 | [**Piattaforma corsi**](02-piattaforma-corsi/) | Vendita di un corso online: pagamento, accesso, rate, passaggi di piano, analisi | Online |
| 3 | [**Sales Copilot**](03-sales-copilot/) | Suggerimenti in diretta durante una call di vendita e analisi finale | Prototipo, provato su call registrate |
| 4 | [**Istruttoria CQS**](04-istruttoria-cqs/) | Lettura e controllo dei documenti di una pratica di cessione del quinto | Prototipo avanzato, provato su dati sintetici |
| 5 | [**Workforce**](05-workforce/) | Agenti AI organizzati in reparti, comandati da Telegram | Prototipo, provato per pochi giorni con Telegram e Google Calendar |
| 6 | [**Produzione video**](06-produzione-video/) | Claude monta video da riprese grezze: tagli, grafiche, sottotitoli, controllo finale | In uso per video reali, su un solo PC |

I progetti sono indipendenti. [`libreria-omni/`](libreria-omni/) contiene i moduli comuni usati dai progetti 4 e 5.

## Principi comuni

- **Il codice mette i limiti, non il prompt.** Un agente AI non può superare un tetto di invii o saltare un'approvazione.
- **La persona decide dove conta.** Il sistema propone e spiega; le azioni delicate aspettano un sì.
- **Lo stesso evento non produce due effetti.** Un pagamento notificato due volte crea un solo cliente.
- **Il sistema si ferma da solo.** Se le email respinte superano la soglia, gli invii si bloccano e parte una segnalazione.
- **Le decisioni si ricostruiscono.** In CRM, Istruttoria e Workforce finiscono in registri concatenati: modificarne una riga si nota.

## Struttura

Ogni progetto ha il proprio README con scopo, funzionamento, avvio, test e limiti. La cartella `src/` contiene il codice, `tests/` i test,
`docs/` (o `wiki/`) la documentazione. [`strumenti/`](strumenti/) contiene lo script di verifica.

## Compilare e provare

Servono .NET SDK 10 e Python 3.12. I pacchetti arrivano tutti da nuget.org.

```bash
git config --global core.longpaths true   # solo su Windows: alcuni percorsi sono lunghi
pip install pyyaml pytest pydantic numpy scipy soundfile   # per i test in Python; ffmpeg per due test del progetto 6
bash strumenti/verifica.sh                # compila le soluzioni e lancia i test
```

| Progetto | Test automatici |
|---|---|
| CRM Outreach | 716 |
| Piattaforma corsi | 790 |
| Sales Copilot | 23 |
| Istruttoria CQS | 1.064 |
| Workforce | 1.121 |
| Produzione video | 51 |
| **Totale** | **3.765** |

Lo script esclude i test che chiamano un modello AI vero o richiedono un browser.

## Configurazione e dati

Password e chiavi si passano con variabili d'ambiente. Gli indirizzi `example.com` nei file di configurazione vanno sostituiti con i propri.
I dati nei test sono inventati e i documenti di Istruttoria CQS sono sintetici.

## Autori

Alessandro Piacentini.
