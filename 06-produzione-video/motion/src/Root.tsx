import React from "react";
import { CalculateMetadataFunction, Composition } from "remotion";
import { TestComp } from "./TestComp";
import {
  Chiusura,
  Codice,
  GitGrafo,
  Confronto,
  Grafico,
  NomeTitolo,
  Numero,
  ParolaChiave,
  Punti,
  Schema,
  Sigla,
} from "./geco/scene";
import { Embedding, RagFlusso, SpazioVettori, WikiAlbero } from "./geco/memoria";
import { FPS_V, Verticale, durataVerticale, verticaleDefault } from "./geco/verticale/Verticale";

const FPS = 30;
// eslint-disable-next-line @typescript-eslint/no-explicit-any
const durata: CalculateMetadataFunction<any> = async ({ props }) => ({
  durationInFrames: Math.max(15, Math.round(((props.durata_s as number) || 6) * FPS)),
});

// eslint-disable-next-line @typescript-eslint/no-explicit-any
const scene: [string, React.FC<any>, Record<string, unknown>][] = [
  ["Punti", Punti, { durata_s: 8, pip: true, kicker: "Modulo 1", titolo: "Cosa impari", punti: [{ testo: "Primo punto", appare: 0.8 }, { testo: "Secondo punto", appare: 1.6 }] }],
  ["Schema", Schema, { durata_s: 8, pip: true, titolo: "Pipeline agentica", nodi: [{ id: "a", testo: "Input" }, { id: "b", testo: "Agente", evidenzia: true }, { id: "c", testo: "Output" }], archi: [{ da: "a", a: "b" }, { da: "b", a: "c" }] }],
  ["Confronto", Confronto, { durata_s: 8, pip: true, titolo: "Cloud o on-prem?", sinistra: { titolo: "Cloud", punti: [{ testo: "Subito pronto" }] }, destra: { titolo: "On-prem", punti: [{ testo: "Dati in casa" }] } }],
  ["Grafico", Grafico, { durata_s: 8, pip: true, titolo: "Esempio", unita: "%", barre: [{ etichetta: "A", valore: 42 }, { etichetta: "B", valore: 28 }] }],
  ["Numero", Numero, { durata_s: 6, pip: true, valore: 76, suffisso: "%", etichetta: "delle PMI non ha ancora investito in AI" }],
  ["Codice", Codice, { durata_s: 8, pip: true, titolo: "Prima chiamata API", file: "app.py", codice: "import anthropic\nclient = anthropic.Anthropic()\n", evidenzia: [{ righe: [2, 2], appare: 1 }] }],
  ["GitGrafo", GitGrafo, { durata_s: 8, pip: true, titolo: "Branch e merge", rami: [{ nome: "main" }, { nome: "nuovo-branch" }], commit: [{ id: "a", ramo: 0, col: 0, testo: "commit" }, { id: "b", ramo: 0, col: 1 }, { id: "c", ramo: 1, col: 2, padre: "b", testo: "modifica" }, { id: "d", ramo: 0, col: 3, merge: "c", testo: "merge" }] }],
  ["WikiAlbero", WikiAlbero, { durata_s: 8, pip: true, titolo: "Wiki LLM", nodi: [{ id: "r", testo: "root.md", tipo: "root", livello: 0 }] }],
  ["Embedding", Embedding, { durata_s: 8, pip: true, titolo: "Embedding", testo: "Siamo aperti dalle 9 alle 19", denso: { appare: 2 } }],
  ["SpazioVettori", SpazioVettori, { durata_s: 8, pip: true, titolo: "Ricerca", documenti: [{ id: "a", testo: "Orari", ang: 30 }], domanda: { testo: "Quando siete aperti?", ang: 35, appare: 1 } }],
  ["RagFlusso", RagFlusso, { durata_s: 8, pip: true, titolo: "RAG", corsie: [{ titolo: "Salvataggio", passi: [{ testo: "Testo" }] }] }],
  ["ParolaChiave", ParolaChiave, { durata_s: 4, testo: "RAG", sotto: "Retrieval-Augmented Generation" }],
  ["NomeTitolo", NomeTitolo, { durata_s: 5, nome: "Nome Cognome", ruolo: "Ruolo" }],
  ["Sigla", Sigla, { durata_s: 4, modulo: "Modulo 0", titolo: "Introduzione al corso" }],
  ["Chiusura", Chiusura, { durata_s: 4, testo: "Ci vediamo nella prossima lezione", sotto: "Titolo del corso" }],
];

export const RemotionRoot: React.FC = () => {
  return (
    <>
      <Composition
        id="TestComp"
        component={TestComp}
        durationInFrames={90}
        fps={30}
        width={1920}
        height={1080}
        defaultProps={{ title: "Prova" }}
      />
      <Composition
        id="Verticale"
        component={Verticale}
        fps={FPS_V}
        width={1080}
        height={1920}
        durationInFrames={600}
        defaultProps={verticaleDefault}
        calculateMetadata={durataVerticale}
      />
      {scene.map(([id, comp, def]) => (
        <Composition
          key={id}
          id={id}
          component={comp}
          fps={FPS}
          width={1920}
          height={1080}
          durationInFrames={180}
          defaultProps={def}
          calculateMetadata={durata}
        />
      ))}
    </>
  );
};
