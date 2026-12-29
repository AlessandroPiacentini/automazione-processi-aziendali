# Dati

Tutti i documenti sono sintetici: generati da programmi, con persone e pratiche di fantasia. Quando un commento o un report parla di "fascicoli reali" intende i file effettivi del corpus, non pratiche di clienti.

I nomi delle persone sono combinazioni casuali: ogni somiglianza è involontaria. Nei testi compaiono come esempio alcune aziende esistenti (Pitagora, IBL Banca, Prestitalia, Compass Banca, Dynamica Retail, AXA, Generali Italia, Poste Vita, Cardif), l'intermediario "Mediazione Creditizia GE.CO. S.r.l." ed enti pubblici come l'INPS. Nessuno di loro ha fornito documenti.

| Cartella | Contenuto |
|---|---|
| [`definizioni/prodotti`](definizioni/prodotti) | 12 prodotti di credito in YAML. Ogni file dichiara quanto è attendibile: diversi sono bozze. |
| [`definizioni/comune`](definizioni/comune) | catalogo dei tipi di documento e dei campi |
| [`definizioni/esempi`](definizioni/esempi/prestito-personale/00-INDICE.md) | 3 fascicoli di prestito personale |
| [`policy`](policy) | parametri modificabili senza toccare la definizione |
| [`demo_per_caso`](demo_per_caso/00-INDICE.md) | 18 casi dimostrativi, 43 fascicoli |
| [`cqs-demo/corpus`](cqs-demo/corpus) | corpora per misurare estrazione e controlli |
| [`cqs-demo/liste`](cqs-demo/liste) | lista fittizia di persone politicamente esposte |

## Corpora

| Corpus | Contenuto |
|---|---|
| `D1` | 25 PDF puliti |
| `D3` | 6 scansioni simulate |
| `D4` | 18 foto simulate, tre livelli di degrado |
| `spike-immagini` | 5 foto, prima prova |
| `coerenza` | 20 casi per il giudice di coerenza |
| [`realistico`](cqs-demo/corpus/realistico/cqs-corpus/README.md) | 25 fascicoli, 215 documenti in PDF, scansione e foto simulata |

Accanto ai documenti dei corpora c'è un file JSON con i valori esatti (*ground truth*), usato per confrontare ciò che il sistema legge con ciò che c'è scritto. I documenti `D1`, `D3` e `D4` riportano a piè di pagina "dati interamente fittizi"; quelli del corpus realistico e dei casi dimostrativi non hanno questa dicitura.
