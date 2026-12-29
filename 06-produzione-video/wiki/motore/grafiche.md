# Grafiche animate

Progetto Remotion in `motion/`. Le composizioni sono registrate in [`Root.tsx`](../../motion/src/Root.tsx); colori e animazioni in
[`tema.tsx`](../../motion/src/geco/tema.tsx).

| Composizione | Proprietà principali | Uso |
|---|---|---|
| `Punti` | `titolo`, `punti[]`, `numerati?` | Elenchi e passaggi |
| `Schema` | `titolo`, `nodi[]`, `archi[]` | Flussi e architetture |
| `Confronto` | `titolo`, `sinistra`, `destra` | Due alternative |
| `Grafico` | `titolo`, `unita?`, `barre[]`, `fonte?` | Barre |
| `Numero` | `valore`, `etichetta`, `fonte?` | Una cifra grande |
| `Codice` | `file?`, `codice`, `evidenzia[]` | Codice |
| `GitGrafo` | `rami[]`, `commit[]` | Branch e merge |
| `WikiAlbero`, `Embedding`, `SpazioVettori`, `RagFlusso` | vedi `memoria.tsx` | Spiegare memoria e ricerca semantica |
| `ParolaChiave`, `NomeTitolo` | `testo` / `nome`, `ruolo` | Sovrimpressioni |
| `Sigla`, `Chiusura` | `titolo` / `testo` | Apertura e chiusura |
| `Verticale` | vedi [verticale2](verticale2.md) | Video 9:16 |

- `Codice` con riquadro: le righe oltre circa 46 caratteri vengono tagliate.
- La grafica deve partire quando compare il primo elemento, altrimenti si vede un riquadro vuoto.

## Caratteri
Inter e JetBrains Mono (licenza OFL) non sono inclusi. Vanno copiati in `motion/public/fonts/` con i nomi indicati in `tema.tsx` e, per i
sottotitoli impressi, in `assets/font/`. Se mancano, le grafiche usano i caratteri di sistema.
