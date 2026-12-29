import React, { useMemo } from "react";
import { interpolate, useCurrentFrame, useVideoConfig } from "remotion";
import { C } from "../tema";
import { Evidenziato, GIALLO, LARGO, SAFE, combacia, ease, norm, useT } from "./comuni";
import type { Capitolo, Parola, Titolo } from "./tipi";

// ------------------------------------------------------------------ titolo-hook (pieno dal fotogramma 0)
export const TitoloHook: React.FC<{ t: Titolo; centroY: number }> = ({ t, centroY }) => {
  const f = useCurrentFrame();
  const { fps } = useVideoConfig();
  const fine = t.a_s * fps;
  const kOut = interpolate(f, [fine - 5, fine], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp" });
  if (f >= fine) return null;
  const scuro = t.stile === "scuro";
  const col = t.colore ?? C.verde;
  const len = t.testo.length;
  const pad = 44;
  const fs = Math.max(58, Math.min(96, Math.floor((LARGO - 2 * pad) / (0.56 * (len / 2 + 2)))));
  // micro-respiro: niente entrata (leggibile al fotogramma 0), solo un leggero assestamento
  const sc = interpolate(f, [0, 8], [1.02, 1], { extrapolateRight: "clamp", easing: ease }) * (1 - 0.08 * kOut);
  return (
    <div style={{ position: "absolute", left: SAFE.l, width: LARGO, top: centroY, transform: `translateY(-50%) scale(${sc})`, opacity: 1 - kOut, display: "flex", justifyContent: "center" }}>
      <div
        style={{
          background: scuro ? C.ink : "#FFFFFF",
          color: scuro ? C.text : C.ink,
          borderRadius: 30,
          padding: `${pad * 0.7}px ${pad}px`,
          fontSize: fs,
          fontWeight: 800,
          lineHeight: 1.12,
          letterSpacing: -fs * 0.02,
          textAlign: "center",
          textWrap: "balance",
          boxShadow: "0 24px 70px rgba(0,0,0,0.45)",
          border: scuro ? `3px solid ${col}` : "none",
          maxWidth: LARGO,
          boxSizing: "border-box",
        }}
      >
        <Evidenziato
          testo={t.testo}
          parole={t.evidenzia}
          stile={(on) =>
            on
              ? scuro
                ? { color: col }
                : { background: col, color: C.ink, borderRadius: 12, padding: "0 10px", margin: "0 -4px", boxDecorationBreak: "clone", WebkitBoxDecorationBreak: "clone" }
              : {}
          }
        />
      </div>
    </div>
  );
};

// ------------------------------------------------------------------ sottotitoli 1–3 parole
type Gruppo = { s: number; e: number; parole: Parola[] };

export const raggruppa = (parole: Parola[], maxParole = 3, maxCar = 16): Gruppo[] => {
  const out: Gruppo[] = [];
  let cur: Parola[] = [];
  const chiudi = () => {
    if (cur.length) out.push({ s: cur[0].s, e: cur[cur.length - 1].e, parole: cur });
    cur = [];
  };
  for (const w of parole) {
    const testo = [...cur, w].map((x) => x.w).join(" ");
    if (cur.length && (cur.length >= maxParole || testo.length > maxCar || w.s - cur[cur.length - 1].e > 0.35 || /[.?!,;:]$/.test(cur[cur.length - 1].w))) chiudi();
    cur.push(w);
  }
  chiudi();
  // ogni gruppo resta fino all'inizio del successivo (max 0,35 s di coda)
  return out.map((g, i) => ({ ...g, e: Math.min(i + 1 < out.length ? out[i + 1].s : Infinity, g.e + 0.35) }));
};

export const Sottotitoli: React.FC<{
  parole: Parola[];
  evidenzia?: string[];
  colore?: string;
  stile?: "contorno" | "pillola";
  centroY: number;
}> = ({ parole, evidenzia = [], colore = C.verde, stile = "contorno", centroY }) => {
  const t = useT();
  const gruppi = useMemo(() => raggruppa(parole), [parole]);
  const chiavi = useMemo(() => new Set(evidenzia.map(norm)), [evidenzia]);
  const g = gruppi.find((x) => t >= x.s - 0.03 && t < x.e);
  if (!g) return null;
  const kIn = interpolate(t, [g.s - 0.03, g.s + 0.09], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp", easing: ease });
  const fs = 80; // 7,4% della larghezza
  const pillola = stile === "pillola";
  return (
    <div style={{ position: "absolute", left: SAFE.l, width: LARGO, top: centroY, transform: `translateY(-50%) scale(${0.88 + 0.12 * kIn})`, display: "flex", justifyContent: "center" }}>
      <div
        style={{
          fontSize: fs,
          fontWeight: 800,
          lineHeight: 1.1,
          letterSpacing: -1,
          textAlign: "center",
          color: "#FFFFFF",
          padding: pillola ? "12px 30px 16px" : 0,
          borderRadius: 26,
          background: pillola ? "rgba(10,16,28,0.88)" : "transparent",
          maxWidth: LARGO,
          ...(pillola
            ? {}
            : { WebkitTextStroke: "16px #0A101C", paintOrder: "stroke fill", textShadow: "0 6px 18px rgba(0,0,0,0.55)" }),
        }}
      >
        {g.parole.map((w, i) => {
          const on = combacia(w.w, chiavi);
          const ora = t >= w.s && t < (g.parole[i + 1]?.s ?? g.e);
          return (
            <span key={i} style={{ color: on ? colore : "#FFFFFF", display: "inline-block", margin: "0 0.2em", transform: `scale(${ora ? 1.06 : 1})` }}>
              {w.w}
            </span>
          );
        })}
      </div>
    </div>
  );
};

// ------------------------------------------------------------------ contatore di capitolo
export const CapitoloPill: React.FC<{ c: string | Capitolo[] }> = ({ c }) => {
  const t = useT();
  const lista = typeof c === "string" ? [{ testo: c, da: 0 }] : c;
  const cur = [...lista].reverse().find((x) => t >= x.da);
  if (!cur) return null;
  const k = interpolate(t, [cur.da, cur.da + 0.2], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp", easing: ease });
  return (
    <div style={{ position: "absolute", left: SAFE.l, top: SAFE.top + 6, display: "flex", alignItems: "center", gap: 12, background: C.verde, color: C.ink, fontSize: 38, fontWeight: 800, padding: "8px 24px", borderRadius: 40, transform: `scale(${0.85 + 0.15 * k})`, transformOrigin: "left center", boxShadow: "0 10px 30px rgba(0,0,0,0.35)" }}>
      {cur.testo}
    </div>
  );
};

export { GIALLO };
