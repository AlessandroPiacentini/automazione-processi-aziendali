# Casi dimostrativi per la cessione del quinto

18 casi, 43 fascicoli. Ogni cartella dimostra una situazione. Nella demo web si scelgono da "Prova con un esempio". Persone e pratiche sono di fantasia.

La demo legge titoli e descrizioni da questa tabella: il formato delle righe va mantenuto. L'esito atteso è anche in [`esiti-attesi.json`](esiti-attesi.json), letto dai test.

| # | Cartella | Cosa dimostra | Esito atteso |
|---|---|---|---|
| 01 | `01-pulito` | Pratica pulita — Documenti coerenti, quota disponibile. | proposta di delibera |
| 02 | `02-quota-satura` | Quota già satura — Quinto già tutto impegnato. | non idoneo |
| 03 | `03-quota-vitale` | Quota vitale (pensionato) — Pensione bassa: la rata intaccherebbe il minimo garantito. | non idoneo |
| 04 | `04-doppio-quinto` | Doppio quinto — Cessione più delega entro il limite di cumulo. | proposta di delibera, salvo il fascicolo 289 |
| 05 | `05-incoerenza-cu-busta` | Certificazione unica gonfiata — Reddito della certificazione unica diverso dalla pensione mensile. | bloccato: confronto |
| 06 | `06-incoerenza-datore` | Datore diverso tra documenti — Datori di lavoro diversi fra busta paga e certificato. | bloccato: confronto |
| 07 | `07-incoerenza-qualifica` | Qualifica vs importo — Qualifica poco credibile rispetto allo stipendio. | **non funziona**, vedi sotto |
| 08 | `08-incoerenza-anzianita-tfr` | TFR implausibile — TFR oltre 30 volte quello atteso per l'anzianità. | bloccato: confronto |
| 09 | `09-doc-mancante` | Documento mancante — Manca la certificazione unica. | integrazione richiesta |
| 10 | `10-doc-scaduto` | Documento scaduto — Carta d'identità scaduta alla data dell'istruttoria. | bloccato: confronto |
| 11 | `11-iban-errato` | IBAN non valido — IBAN con cifre di controllo sbagliate. | bloccato: controllo formale |
| 12 | `12-nato-estero` | Nato all'estero — Codice fiscale di persona nata all'estero, da accettare. | proposta di delibera |
| 13 | `13-part-time` | Part-time — Netto ridotto: la quota si calcola sul netto effettivo. | proposta di delibera |
| 14 | `14-quattordicesima` | 14ª mensilità — Il rateo di quattordicesima non va scambiato per il netto. | proposta di delibera |
| 15 | `15-bassa-qualita` | Foto degradata — Un documento arriva come foto degradata. | ricarica richiesta |
| 16 | `16-pep` | Persona politicamente esposta — Nominativo nella lista fittizia di persone politicamente esposte. | verifica rafforzata |
| 17 | `17-polizza-capitale-insufficiente` | Polizza vita sottocapitalizzata — Capitale assicurato pari al 70% del finanziamento. | bloccato: confronto |
| 18 | `18-polizza-durata-insufficiente` | Polizza vita più corta del piano — Polizza di 84 mesi per un piano di 108. | bloccato: confronto |

## Note

**Caso 04.** Il fascicolo 289 è di un pensionato, per il quale il limite resta un solo quinto, già impegnato. L'esito corretto è "non idoneo".

**Caso 07: non funziona.** È l'unico che dipende dal giudizio del modello linguistico. La qualifica nei documenti è stata cambiata in "Dirigente" a stipendio invariato, ma nelle prove annotate il modello ha considerato la coppia plausibile e non ha segnalato nulla. In ogni caso il giudice può solo segnalare, non bloccare.

**Caso 15.** Le applicazioni non leggono le immagini: rifiutano la foto perché è un'immagine, non perché ne misurino la qualità. Il controllo di nitidezza esiste nel codice ma non è collegato.

**Caso 16.** Il risultato richiede la lista fittizia: sempre attiva nella demo web, da attivare nel Server con `Ambiente=demo`.

## Fascicoli inclusi per caso

- **01-pulito**: 01-pensionato-pulito-mezzetta, 02-pensionato-pulito-versace, 03-pensionato-pulito-bottigliero
- **02-quota-satura**: 81-pensionato-quota-satura-vattimo, 85-pensionato-quota-satura-iacovelli, 89-pensionato-quota-satura-righi
- **03-quota-vitale**: 290-pensionato-quota-vitale-tomasini, 306-pensionato-quota-vitale-gianinazzi
- **04-doppio-quinto**: 288-statale-doppio-quinto-cabrini, 289-pensionato-doppio-quinto-aporti, 304-statale-doppio-quinto-treccani
- **05-incoerenza-cu-busta**: 82-pensionato-incoerenza-cu-busta-accardo, 86-pensionato-incoerenza-cu-busta-tarantino, 90-pensionato-incoerenza-cu-busta-duse
- **06-incoerenza-datore**: 281-privato-incoerenza-datore-piazzi, 297-privato-incoerenza-datore-ferrazzi
- **07-incoerenza-qualifica**: 282-privato-incoerenza-qualifica-nordio, 298-privato-incoerenza-qualifica-casaleggio
- **08-incoerenza-anzianita-tfr**: 283-privato-incoerenza-anzianita-tfr-govoni, 299-privato-incoerenza-anzianita-tfr-garzoni
- **09-doc-mancante**: 83-pensionato-doc-mancante-turrini, 87-pensionato-doc-mancante-sanudo, 91-pensionato-doc-mancante-platini
- **10-doc-scaduto**: 285-privato-doc-scaduto-ferrucci, 286-statale-doc-scaduto-morellato, 291-pensionato-doc-scaduto-cerquiglini
- **11-iban-errato**: 280-privato-iban-errato-tencalla, 292-pensionato-iban-errato-castiglione, 296-privato-iban-errato-tarantini
- **12-nato-estero**: 279-privato-nato-estero-sandi, 287-statale-nato-estero-cicilia, 295-privato-nato-estero-ramazzotti
- **13-part-time**: 277-privato-part-time-antonello, 293-privato-part-time-canali
- **14-quattordicesima**: 278-privato-quattordicesima-crespi, 294-privato-quattordicesima-morricone
- **15-bassa-qualita**: 84-pensionato-bassa-qualita-canali, 88-pensionato-bassa-qualita-mazzanti, 92-pensionato-bassa-qualita-ricolfi
- **16-pep**: 284-privato-pep-foa, 300-privato-pep-armellini
- **17-polizza-capitale-insufficiente**: 307-privato-polizza-capitale-insufficiente
- **18-polizza-durata-insufficiente**: 308-privato-polizza-durata-insufficiente
