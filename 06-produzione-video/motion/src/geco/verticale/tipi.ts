/** Props della composizione `Verticale` (scritte da engine/verticale2.py in props.json). Tempi in secondi del video montato. */

export type Parola = { w: string; s: number; e: number };

export type Titolo = {
  testo: string;
  evidenzia?: string[];
  colore?: string; // colore della parola chiave (default verde del tema)
  stile?: "chiaro" | "scuro"; // riquadro bianco (default) o inchiostro
  a_s: number; // fino a quando resta (da 0)
};

export type Vista = { x: number; y: number; scala: number }; // x,y = punto (0–1) della sorgente portato al centro

export type Scheda =
  | { da: number; a: number; tipo: "parola"; props: { testo: string; sopra?: string; sotto?: string; colore?: string; chiaro?: boolean } }
  | { da: number; a: number; tipo: "punti"; props: { titolo?: string; kicker?: string; punti: (string | { testo: string; appare?: number })[]; numerati?: boolean; ogni?: number; chiaro?: boolean } }
  | { da: number; a: number; tipo: "contatore"; props: { da?: number; a: number; prefisso?: string; suffisso?: string; etichetta?: string; decimali?: number; durata?: number; barra?: boolean } }
  | { da: number; a: number; tipo: "chat"; props: { domanda: string; risposta: string; nome_ai?: string; cps?: number; risposta_da?: number } }
  | { da: number; a: number; tipo: "terminale"; props: { titolo?: string; righe: { cmd?: string; out?: string; pausa?: number }[]; cps?: number } }
  | { da: number; a: number; tipo: "codice"; props: { file?: string; codice: string; evidenzia?: number[]; cps?: number; scrivi?: boolean } }
  | { da: number; a: number; tipo: "confronto"; props: { titolo?: string; prima: { titolo?: string; punti: string[] }; dopo: { titolo?: string; punti: string[] }; dopo_da?: number } }
  | { da: number; a: number; tipo: "immagine"; props: { file: string; didascalia?: string; zoom?: [number, number]; adatta?: "cover" | "contain"; cornice?: boolean } }
  | { da: number; a: number; tipo: "messaggi" | "numerate" | "barre" | "foglio" | "recensione" | "icone" | "contesto"; props: any }
  | {
      da: number;
      a: number;
      tipo: "clip";
      props: {
        file: string;
        t_file?: number; // secondo del file da cui partire
        w?: number; // dimensioni del file sorgente (default 1920x1080)
        h?: number;
        crop?: [number, number, number, number]; // x,y,w,h in px della sorgente (opzionale)
        da_vista?: Vista;
        a_vista?: Vista;
        anim?: [number, number]; // finestra del movimento in s relativi alla scheda (default [0.3, 0.7])
        didascalia?: string;
        cornice?: boolean;
      };
    };

export type Punch = { da: number; a: number; scala?: number };

export type Cta = {
  parola: string;
  testo?: string; // es. "e ti mando la guida gratis"
  prima?: string; // riga sopra "Commenta", es. "Per saperne di più"
  da: number;
  utente?: string; // nome del finto commentatore
  handle?: string; // account che risponde
  risposta?: string;
};

export type Capitolo = { testo: string; da: number };

export type VerticaleProps = {
  durata_s: number;
  camera: string; // relativo a motion/public o URL
  layout: "split" | "pieno";
  crop_y?: number; // split: px della camera (1080x1920) da cui parte la finestra 1080x960
  volto_y?: number; // pieno: y del volto per il punch-in (default 620)
  titolo?: Titolo;
  parole?: Parola[];
  evidenzia?: string[];
  colore_evidenzia?: string;
  stile_sottotitoli?: "contorno" | "pillola";
  sopra?: Scheda[];
  punch?: Punch[];
  cta?: Cta;
  contatore_capitolo?: string | Capitolo[];
  muto?: boolean; // non usare l'audio della camera (il motore lo rimette con ffmpeg)
};
