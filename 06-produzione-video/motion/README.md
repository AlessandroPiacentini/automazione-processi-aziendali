# Grafiche animate

Progetto [Remotion](https://www.remotion.dev/) (React e TypeScript). Le grafiche sono componenti che ricevono testi e tempi in JSON; il motore Python le
genera da solo durante il montaggio.

| File | Contenuto |
|---|---|
| `src/Root.tsx` | Elenco delle composizioni con dati di esempio |
| `src/geco/scene.tsx` | Grafiche 16:9: punti, schema, confronto, grafico, codice, sigla, chiusura |
| `src/geco/memoria.tsx` | Animazioni su memoria, embedding e ricerca semantica |
| `src/geco/tema.tsx` | Colori, caratteri, animazioni comuni |
| `src/geco/verticale/` | Video 9:16: inquadratura, titolo, sottotitoli, schede, invito finale |

```bash
npm ci
npm run dev       # anteprima interattiva
npx remotion still src/index.ts Schema schema.png --frame=120
```

Proprietà e uso: [grafiche](../wiki/motore/grafiche.md) e [video verticali](../wiki/motore/verticale2.md).
