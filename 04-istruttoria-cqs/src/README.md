# Progetti applicativi

| Progetto | Ruolo |
|---|---|
| [`GECO.Omni.Cqs.Server`](GECO.Omni.Cqs.Server/README.md) | Prodotto: API REST, pagina operatore, database, registro |
| [`GECO.Omni.App.IstruttoriaDemoWeb`](GECO.Omni.App.IstruttoriaDemoWeb/README.md) | Demo web, dati in memoria |
| [`GECO.Omni.Cqs.Core`](GECO.Omni.Cqs.Core/README.md) | Regole della cessione del quinto |
| [`GECO.Omni.Cqs.Abstractions`](GECO.Omni.Cqs.Abstractions/README.md) | Tipi e interfacce del dominio |
| [`GECO.Omni.Cqs.Tools`](GECO.Omni.Cqs.Tools/README.md) | Strumenti per un agente LLM, oggi non usati dalle due applicazioni |

Server e demo condividono il motore generico `GECO.Omni.Istruttoria.*`, in `../libreria-omni` rispetto alla radice del progetto. Il motore legge la definizione YAML del prodotto; da `Cqs.Core` arrivano il calcolo della quota cedibile e lo screening dimostrativo.

`Cqs.Core` contiene anche una prima versione del flusso, scritta solo per la CQS: estrattori, completezza, coerenza e fascicolo. È coperta dai test ma le due applicazioni non la usano. Il [README di Core](GECO.Omni.Cqs.Core/README.md) distingue le due parti.
