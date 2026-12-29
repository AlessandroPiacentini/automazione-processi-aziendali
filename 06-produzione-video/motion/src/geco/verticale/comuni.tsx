import React from "react";
import { Easing, interpolate, staticFile, useCurrentFrame, useVideoConfig } from "remotion";
import { C } from "../tema";

/** Formato verticale 9:16. */
export const VW = 1080;
export const VH = 1920;
export const META = VH / 2; // linea di divisione nel layout "split"

/**
 * Zone coperte dall'interfaccia di Reels/TikTok/Shorts: nessun testo qui.
 * - basso 20% (descrizione, audio, barra)  -> y > 1536
 * - destra 12% (like, commenti, condividi) -> x > 950
 * - alto ~6% (intestazione "Reels")        -> y < 115
 */
export const SAFE = { l: 64, r: Math.round(VW * 0.12), top: 120, bottom: Math.round(VH * 0.8) };
export const LARGO = VW - SAFE.l - SAFE.r; // 886 px di larghezza utile per i testi

export const GIALLO = "#FFD84D";
export const CHIARO = { bg: "#F6F5F1", card: "#FFFFFF", ink: "#141413", muted: "#6B6A66", line: "rgba(20,20,19,0.10)" };

export const ease = Easing.bezier(0.22, 1, 0.36, 1); // easeOutQuint morbido
export const easeIO = Easing.bezier(0.65, 0, 0.35, 1);

/** Percorso di un file: URL (http/https/data) così com'è, altrimenti relativo a motion/public. */
export const src = (p: string) => (/^(https?:|data:|blob:)/.test(p) ? p : staticFile(p.replace(/^\/+/, "").replace(/\\/g, "/")));

/** Avanzamento 0→1 tra due secondi con easing (clamp). */
export const useProg = (t0: number, t1: number, e = ease) => {
  const f = useCurrentFrame();
  const { fps } = useVideoConfig();
  if (t1 <= t0) return f / fps >= t0 ? 1 : 0;
  return interpolate(f / fps, [t0, t1], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp", easing: e });
};

export const useT = () => {
  const f = useCurrentFrame();
  const { fps } = useVideoConfig();
  return f / fps;
};

/** Testo con le parole chiave evidenziate (confronto senza maiuscole/punteggiatura). */
export const norm = (s: string) => s.toLowerCase().replace(/[.,;:!?"“”«»()]/g, "").replace(/’/g, "'").trim();
/** Vero se la parola (anche con elisione: "l'agente", "dell'AI") corrisponde a una delle chiavi. */
export const combacia = (parola: string, chiavi: Set<string>) => {
  const n = norm(parola);
  return chiavi.has(n) || chiavi.has(n.slice(n.lastIndexOf("'") + 1));
};

export const Evidenziato: React.FC<{ testo: string; parole?: string[]; stile: (on: boolean, i: number) => React.CSSProperties }> = ({
  testo,
  parole = [],
  stile,
}) => {
  const chiavi = parole.map(norm);
  // supporta anche chiavi di più parole ("prompt engineering")
  const tok = testo.split(/(\s+)/);
  const on: boolean[] = tok.map(() => false);
  const idx = tok.map((t, i) => (t.trim() ? i : -1)).filter((i) => i >= 0);
  for (const k of chiavi) {
    const kk = k.split(/\s+/);
    for (let a = 0; a + kk.length <= idx.length; a++) {
      if (kk.every((w, j) => combacia(tok[idx[a + j]], new Set([w])))) {
        for (let j = 0; j < kk.length; j++) on[idx[a + j]] = true;
        // anche lo spazio interno
        for (let i = idx[a]; i <= idx[a + kk.length - 1]; i++) on[i] = true;
      }
    }
  }
  return (
    <>
      {tok.map((t, i) =>
        t.trim() ? (
          <span key={i} style={stile(on[i], i)}>
            {t}
          </span>
        ) : (
          <span key={i}>{t}</span>
        ),
      )}
    </>
  );
};

/** Sfondo della metà alta: inchiostro del tema con griglia a punti e luci verde/blu. */
export const FondoMeta: React.FC<{ h?: number; chiaro?: boolean }> = ({ h = META, chiaro }) => {
  const t = useT();
  const d = Math.sin(t * 0.35) * 40;
  if (chiaro) return <div style={{ position: "absolute", inset: 0, background: CHIARO.bg }} />;
  return (
    <div style={{ position: "absolute", inset: 0, height: h, background: C.ink, overflow: "hidden" }}>
      <div
        style={{
          position: "absolute",
          inset: 0,
          backgroundImage: "radial-gradient(rgba(255,255,255,0.07) 2px, transparent 2px)",
          backgroundSize: "40px 40px",
        }}
      />
      <div
        style={{
          position: "absolute",
          width: 1100,
          height: 900,
          left: -420 + d,
          top: -420,
          background: "radial-gradient(closest-side, rgba(45,156,219,0.25), transparent)",
        }}
      />
      <div
        style={{
          position: "absolute",
          width: 1000,
          height: 900,
          right: -420,
          bottom: -480 - d,
          background: "radial-gradient(closest-side, rgba(61,220,151,0.18), transparent)",
        }}
      />
    </div>
  );
};

/** Piccola etichetta in maiuscolo sopra le schede. */
export const Kicker: React.FC<{ testo?: string; colore?: string }> = ({ testo, colore = C.verde }) =>
  testo ? (
    <div style={{ fontSize: 30, fontWeight: 700, letterSpacing: 5, textTransform: "uppercase", color: colore, marginBottom: 18 }}>
      {testo}
    </div>
  ) : null;
