import React from "react";
import { interpolate } from "remotion";
import { C } from "../tema";
import { FondoMeta, LARGO, SAFE, ease, useT } from "./comuni";
import type { Cta } from "./tipi";

const Cuore: React.FC<{ pieno: boolean; k: number }> = ({ pieno, k }) => (
  <svg width={40} height={40} viewBox="0 0 24 24" style={{ transform: `scale(${1 + 0.35 * Math.sin(Math.PI * k)})` }}>
    <path
      d="M12 21s-7.5-4.6-9.6-9.2C.9 8.4 3 4.5 6.7 4.5c2.1 0 3.6 1.2 4.3 2.4.7-1.2 2.2-2.4 4.3-2.4 3.7 0 5.8 3.9 4.3 7.3C19.5 16.4 12 21 12 21z"
      fill={pieno ? "#FF3B5C" : "none"}
      stroke={pieno ? "#FF3B5C" : "#8E8E8E"}
      strokeWidth={1.8}
    />
  </svg>
);

const Commento: React.FC<{ nome: string; testo: string; quando: string; avatar: string; iniziale: string; autore?: boolean; cuore?: number; k: number; rientro?: number }> = ({
  nome,
  testo,
  quando,
  avatar,
  iniziale,
  autore,
  cuore = 0,
  k,
  rientro = 0,
}) => (
  <div style={{ display: "flex", gap: 20, alignItems: "flex-start", marginLeft: rientro, opacity: k, transform: `translateY(${(1 - k) * 30}px)` }}>
    <div style={{ minWidth: 72, height: 72, borderRadius: 36, background: avatar, display: "flex", alignItems: "center", justifyContent: "center", color: "#fff", fontWeight: 800, fontSize: 32 }}>{iniziale}</div>
    <div style={{ flex: 1 }}>
      <div style={{ fontSize: 28, color: "#262626", fontWeight: 700, display: "flex", alignItems: "center", gap: 10 }}>
        {nome}
        <span style={{ fontWeight: 500, color: "#8E8E8E" }}>{quando}</span>
        {autore ? <span style={{ fontWeight: 600, color: "#8E8E8E" }}>· Autore</span> : null}
      </div>
      <div style={{ fontSize: 38, color: "#111", fontWeight: 600, marginTop: 4, lineHeight: 1.25 }}>{testo}</div>
      <div style={{ fontSize: 24, color: "#8E8E8E", fontWeight: 600, marginTop: 8 }}>Rispondi</div>
    </div>
    <div style={{ display: "flex", flexDirection: "column", alignItems: "center", paddingTop: 12 }}>
      <Cuore pieno={cuore > 0} k={cuore} />
    </div>
  </div>
);

/** Pannello CTA "Commenta PAROLA" con finto thread di commenti (stile Instagram). */
export const CtaPannello: React.FC<{ cta: Cta; top: number; h: number; sfondo?: boolean }> = ({ cta, top, h, sfondo = true }) => {
  const t = useT() - cta.da;
  if (t < 0) return null;
  const k = interpolate(t, [0, 0.22], [0, 1], { extrapolateRight: "clamp", easing: ease });
  const k1 = interpolate(t, [0.35, 0.6], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp", easing: ease });
  const k2 = interpolate(t, [0.95, 1.2], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp", easing: ease });
  const kc = interpolate(t, [1.45, 1.75], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp" });
  const parola = cta.parola.toUpperCase();
  return (
    <div style={{ position: "absolute", left: 0, right: 0, top, height: h, overflow: "hidden", opacity: k, transform: `translateY(${(1 - k) * 60}px)` }}>
      {sfondo ? <FondoMeta h={h} /> : null}
      <div style={{ position: "absolute", left: SAFE.l, width: LARGO, top: 0, height: h, display: "flex", flexDirection: "column", justifyContent: "center", gap: 30 }}>
        {cta.prima ? <div style={{ fontSize: 50, fontWeight: 700, color: C.verde, lineHeight: 1.15, marginBottom: -14 }}>{cta.prima}</div> : null}
        <div style={{ display: "flex", alignItems: "center", gap: 22, flexWrap: "wrap" }}>
          <div style={{ fontSize: 76, fontWeight: 800, color: C.text, letterSpacing: -2 }}>Commenta</div>
          <div style={{ fontSize: 84, fontWeight: 800, color: C.ink, background: C.verde, padding: "2px 28px 8px", borderRadius: 22, letterSpacing: -1, transform: `scale(${1 + 0.08 * Math.sin(Math.min(1, t / 0.5) * Math.PI)})` }}>{parola}</div>
        </div>
        {cta.testo ? <div style={{ fontSize: 44, fontWeight: 600, color: C.muted, marginTop: -10, lineHeight: 1.2 }}>{cta.testo}</div> : null}
        <div style={{ background: "#FFFFFF", borderRadius: 32, padding: "30px 30px 26px", display: "flex", flexDirection: "column", gap: 26, boxShadow: "0 30px 80px rgba(0,0,0,0.5)" }}>
          <Commento nome={cta.utente ?? "giulia.dev"} quando="1 min" testo={parola} avatar="linear-gradient(135deg,#F58529,#DD2A7B,#8134AF)" iniziale={(cta.utente ?? "g")[0].toUpperCase()} k={k1} cuore={kc} />
          <Commento
            nome={cta.handle ?? "nome.profilo"}
            quando="ora"
            autore
            testo={cta.risposta ?? "Fatto! Ti ho scritto in DM"}
            avatar={C.grad}
            iniziale={(cta.handle ?? "a")[0].toUpperCase()}
            k={k2}
            rientro={92}
          />
        </div>
      </div>
    </div>
  );
};
