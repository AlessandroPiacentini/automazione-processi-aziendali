// Schede in più per i brevi verticali (18/11/2026): chat stile messaggi, schede numerate con "persona",
// barre con fonte, foglio di calcolo, recensione, icone di settori, finestra di contesto.
import React from "react";
import { interpolate } from "remotion";
import { C } from "../tema";
import { FondoMeta, LARGO, SAFE, VW, ease, easeIO, useT } from "./comuni";

type Area = { top: number; bottom: number };
const clamp = { extrapolateLeft: "clamp", extrapolateRight: "clamp" } as const;
const k01 = (t: number, t0: number, d = 0.25) => interpolate(t, [t0, t0 + d], [0, 1], { ...clamp, easing: ease });

const Etichetta: React.FC<{ testo?: string; style?: React.CSSProperties }> = ({ testo = "esempio", style }) => (
  <div style={{ display: "inline-block", fontSize: 24, fontWeight: 800, letterSpacing: 3, textTransform: "uppercase", color: "#0B0F17", background: "#FFD84D", padding: "4px 12px", borderRadius: 8, ...style }}>{testo}</div>
);

const Persona: React.FC<{ size?: number; colore?: string }> = ({ size = 40, colore = C.verde }) => (
  <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke={colore} strokeWidth={2.2} strokeLinecap="round" strokeLinejoin="round">
    <circle cx="12" cy="8" r="4" />
    <path d="M4 21c0-4.4 3.6-8 8-8s8 3.6 8 8" />
  </svg>
);

// ------------------------------------------------------------------ messaggi (chat stile app di messaggistica, generica)
type Msg = { da: "cliente" | "assistente" | "nota"; testo: string; ora?: string; appare?: number };
export const Messaggi: React.FC<{ p: { nome?: string; sotto?: string; messaggi: Msg[]; etichetta?: string }; area: Area }> = ({ p, area }) => {
  const t = useT();
  const vis = p.messaggi.filter((m) => t >= (m.appare ?? 0));
  return (
    <>
      <div style={{ position: "absolute", inset: 0, background: "#0B141A" }} />
      <div style={{ position: "absolute", inset: 0, backgroundImage: "radial-gradient(rgba(255,255,255,0.035) 2px, transparent 2px)", backgroundSize: "34px 34px" }} />
      {/* intestazione */}
      <div style={{ position: "absolute", left: 0, right: 0, top: 0, height: area.top + 30, background: "#1F2C34", display: "flex", alignItems: "flex-end", padding: `0 ${SAFE.r}px 22px ${SAFE.l}px`, gap: 22, boxSizing: "border-box" }}>
        <div style={{ width: 76, height: 76, borderRadius: 38, background: "linear-gradient(135deg,#3DDC97,#2D9CDB)", display: "flex", alignItems: "center", justifyContent: "center", fontSize: 34, fontWeight: 800, color: "#0B141A" }}>SG</div>
        <div style={{ flex: 1 }}>
          <div style={{ fontSize: 38, fontWeight: 700, color: "#E9EDEF" }}>{p.nome ?? "Studio Esempio"}</div>
          <div style={{ fontSize: 26, color: "#8696A0" }}>{p.sotto ?? "assistente automatico"}</div>
        </div>
        <Etichetta testo={p.etichetta ?? "esempio"} style={{ marginBottom: 14 }} />
      </div>
      <div style={{ position: "absolute", left: SAFE.l - 20, width: LARGO + 40, top: area.top + 60, bottom: 960 - area.bottom + 10, display: "flex", flexDirection: "column", justifyContent: "flex-end", gap: 18, overflow: "hidden" }}>
        {vis.map((m, i) => {
          const k = k01(t, m.appare ?? 0, 0.22);
          if (m.da === "nota")
            return (
              <div key={i} style={{ alignSelf: "center", opacity: k, transform: `scale(${0.9 + 0.1 * k})`, display: "flex", alignItems: "center", gap: 14, background: "rgba(61,220,151,0.14)", border: `2px solid ${C.verde}`, color: C.text, fontSize: 36, fontWeight: 700, padding: "14px 26px", borderRadius: 999 }}>
                <span style={{ color: C.verde }}>→</span> {m.testo} <Persona size={38} />
              </div>
            );
          const cl = m.da === "cliente";
          return (
            <div key={i} style={{ alignSelf: cl ? "flex-start" : "flex-end", maxWidth: "82%", opacity: k, transform: `translateY(${(1 - k) * 30}px)` }}>
              <div style={{ background: cl ? "#202C33" : "#005C4B", color: "#E9EDEF", fontSize: 36, lineHeight: 1.32, padding: "16px 22px 12px", borderRadius: cl ? "4px 24px 24px 24px" : "24px 4px 24px 24px", whiteSpace: "pre-wrap" }}>
                {m.testo}
                <div style={{ fontSize: 22, color: "rgba(233,237,239,0.6)", textAlign: "right", marginTop: 4 }}>{m.ora ?? ""}</div>
              </div>
            </div>
          );
        })}
      </div>
    </>
  );
};

// ------------------------------------------------------------------ schede numerate che restano, poi la persona
type Voce = { testo: string; appare?: number };
export const Numerate: React.FC<{ p: { titolo?: string; titolo_appare?: number; voci: Voce[]; sposta?: number; destra?: { titolo: string; appare?: number; righe?: Voce[] }[] }; area: Area }> = ({ p, area }) => {
  const t = useT();
  const ks = p.sposta !== undefined ? interpolate(t, [p.sposta, p.sposta + 0.45], [0, 1], { ...clamp, easing: easeIO }) : 0;
  const wSx = LARGO - (LARGO * 0.46 + 20) * ks;
  const fs = 46 - 10 * ks;
  return (
    <>
      <FondoMeta />
      <div style={{ position: "absolute", left: SAFE.l, top: area.top, width: wSx, height: area.bottom - area.top, display: "flex", flexDirection: "column", justifyContent: "center", gap: 20 - 6 * ks }}>
        {p.titolo ? <div style={{ fontSize: 34, fontWeight: 700, letterSpacing: 4, textTransform: "uppercase", color: C.verde, opacity: k01(t, p.titolo_appare ?? 0), marginBottom: 6 }}>{p.titolo}</div> : null}
        {p.voci.map((v, i) => {
          const k = k01(t, v.appare ?? 0.2 + i * 0.6);
          return (
            <div key={i} style={{ display: "flex", alignItems: "center", gap: 20, opacity: k, transform: `translateX(${(1 - k) * -40}px)`, padding: `${18 - 6 * ks}px 22px`, borderRadius: 22, background: "rgba(255,255,255,0.05)", border: `2px solid ${C.line}` }}>
              <div style={{ minWidth: 58 - 10 * ks, height: 58 - 10 * ks, borderRadius: 29, background: C.verde, color: C.ink, fontWeight: 800, fontSize: 30 - 4 * ks, display: "flex", alignItems: "center", justifyContent: "center" }}>{i + 1}</div>
              <div style={{ fontSize: fs, fontWeight: 700, lineHeight: 1.15, color: C.text }}>{v.testo}</div>
            </div>
          );
        })}
      </div>
      {p.destra && ks > 0 ? (
        <div style={{ position: "absolute", left: SAFE.l + wSx + 30, top: area.top, width: LARGO - wSx - 30, height: area.bottom - area.top, display: "flex", flexDirection: "column", justifyContent: "center", gap: 26, opacity: ks }}>
          {p.destra.map((d, i) => {
            const k = k01(t, d.appare ?? 0);
            return (
              <div key={i} style={{ opacity: k, transform: `translateY(${(1 - k) * 24}px)`, padding: "22px 24px", borderRadius: 24, background: i === 0 ? "rgba(61,220,151,0.12)" : "rgba(45,156,219,0.12)", border: `2px solid ${i === 0 ? C.verde : C.blu}` }}>
                <div style={{ display: "flex", alignItems: "center", gap: 14 }}>
                  {i === 0 ? <Persona size={44} /> : null}
                  <div style={{ fontSize: 44, fontWeight: 800, color: C.text, lineHeight: 1.1 }}>{d.titolo}</div>
                </div>
                {(d.righe ?? []).map((r, j) => (
                  <div key={j} style={{ fontSize: 34, fontWeight: 600, color: C.muted, marginTop: 10, opacity: k01(t, r.appare ?? d.appare ?? 0) }}>
                    · {r.testo}
                  </div>
                ))}
              </div>
            );
          })}
        </div>
      ) : null}
    </>
  );
};

// ------------------------------------------------------------------ barre con fonte
export const Barre: React.FC<{ p: { titolo?: string; barre: { etichetta: string; valore: number; appare?: number }[]; fonte: string; freccia?: { testo: string; appare: number } }; area: Area }> = ({ p, area }) => {
  const t = useT();
  const hMax = area.bottom - area.top - 300;
  const bw = 230;
  const gap = LARGO - 2 * bw;
  return (
    <>
      <FondoMeta />
      <div style={{ position: "absolute", left: SAFE.l, top: area.top, width: LARGO }}>
        {p.titolo ? <div style={{ fontSize: 50, fontWeight: 800, color: C.text, lineHeight: 1.1 }}>{p.titolo}</div> : null}
      </div>
      {p.barre.slice(0, 2).map((b, i) => {
        const a0 = b.appare ?? 0.3 + i;
        const k = interpolate(t, [a0, a0 + 0.9], [0, 1], { ...clamp, easing: easeIO });
        const h = (hMax * b.valore) / 100;
        const x = SAFE.l + i * (bw + gap);
        const col = i === 0 ? C.verde : C.blu;
        return (
          <div key={i} style={{ opacity: k01(t, a0, 0.2) }}>
            <div style={{ position: "absolute", left: x, width: bw, top: area.bottom - 110 - h * k - 90, textAlign: "center", fontSize: 66, fontWeight: 800, color: col, fontVariantNumeric: "tabular-nums" }}>
              {(b.valore * k).toLocaleString("it-IT", { minimumFractionDigits: 1, maximumFractionDigits: 1 })}%
            </div>
            <div style={{ position: "absolute", left: x, width: bw, top: area.bottom - 110 - h * k, height: h * k, borderRadius: "18px 18px 0 0", background: col }} />
            <div style={{ position: "absolute", left: x - 40, width: bw + 80, top: area.bottom - 100, textAlign: "center", fontSize: 34, fontWeight: 700, color: C.text, lineHeight: 1.1 }}>{b.etichetta}</div>
          </div>
        );
      })}
      {p.freccia ? (
        <div style={{ position: "absolute", left: SAFE.l + bw + 20, width: gap - 40, top: area.top + 150, textAlign: "center", opacity: k01(t, p.freccia.appare) }}>
          <svg width={gap - 60} height={60} viewBox={`0 0 ${gap - 60} 60`}>
            <line x1={10} y1={30} x2={gap - 80} y2={30} stroke="#FFD84D" strokeWidth={6} strokeLinecap="round" />
            <path d={`M${gap - 100} 12 L${gap - 72} 30 L${gap - 100} 48`} fill="none" stroke="#FFD84D" strokeWidth={6} strokeLinecap="round" strokeLinejoin="round" />
          </svg>
          <div style={{ fontSize: 40, fontWeight: 800, color: "#FFD84D", marginTop: 6 }}>{p.freccia.testo}</div>
        </div>
      ) : null}
      <div style={{ position: "absolute", left: SAFE.l, width: LARGO, top: area.bottom - 34, fontSize: 24, color: C.muted }}>Fonte: {p.fonte}</div>
    </>
  );
};

// ------------------------------------------------------------------ foglio di calcolo
export const Foglio: React.FC<{ p: { titolo?: string; colonne: string[]; righe: string[][] | number; colonne_appare?: number; righe_appare?: number; evidenzia_col?: { col: number; appare: number } }; area: Area }> = ({ p, area }) => {
  const t = useT();
  const righe: string[][] = typeof p.righe === "number" ? Array.from({ length: p.righe }, () => p.colonne.map(() => "")) : p.righe;
  const nVis = Math.min(righe.length, 9);
  const kC = k01(t, p.colonne_appare ?? 0);
  const rowH = (area.bottom - area.top - 160) / (nVis + 1);
  const wNum = 64;
  const wCol = (LARGO + 40 - wNum) / p.colonne.length;
  return (
    <>
      <FondoMeta />
      <div style={{ position: "absolute", left: SAFE.l, top: area.top, width: LARGO, display: "flex", justifyContent: "space-between", alignItems: "center" }}>
        <div style={{ fontSize: 46, fontWeight: 800, color: C.text }}>{p.titolo ?? "Lista aziende"}</div>
        <div style={{ fontSize: 28, fontWeight: 700, color: C.muted }}>{typeof p.righe === "number" ? `${p.righe} righe` : ""}</div>
      </div>
      <div style={{ position: "absolute", left: SAFE.l - 20, top: area.top + 90, width: LARGO + 40, borderRadius: 18, overflow: "hidden", background: "#FFFFFF", boxShadow: "0 20px 60px rgba(0,0,0,0.45)" }}>
        <div style={{ display: "flex", height: rowH, background: "#F1F3F4", borderBottom: "2px solid #DADCE0" }}>
          <div style={{ width: wNum, borderRight: "2px solid #DADCE0" }} />
          {p.colonne.map((c, j) => {
            const ev = p.evidenzia_col && p.evidenzia_col.col === j && t >= p.evidenzia_col.appare;
            return (
              <div key={j} style={{ width: wCol, display: "flex", alignItems: "center", padding: "0 16px", boxSizing: "border-box", borderRight: "2px solid #DADCE0", fontSize: 30, fontWeight: 800, color: ev ? "#0B7A4B" : "#202124", background: ev ? "rgba(61,220,151,0.25)" : "transparent", opacity: kC }}>
                {c}
              </div>
            );
          })}
        </div>
        {righe.slice(0, nVis).map((r, i) => {
          const k = k01(t, (p.righe_appare ?? 0) + i * 0.06, 0.18);
          return (
            <div key={i} style={{ display: "flex", height: rowH, borderBottom: "1px solid #E8EAED", opacity: k }}>
              <div style={{ width: wNum, display: "flex", alignItems: "center", justifyContent: "center", fontSize: 24, color: "#5F6368", background: "#F8F9FA", borderRight: "2px solid #DADCE0" }}>{i + 1}</div>
              {r.map((c, j) => (
                <div key={j} style={{ width: wCol, display: "flex", alignItems: "center", padding: "0 16px", boxSizing: "border-box", borderRight: "1px solid #E8EAED", fontSize: 28, color: "#202124", whiteSpace: "nowrap", overflow: "hidden" }}>
                  {c}
                </div>
              ))}
            </div>
          );
        })}
      </div>
    </>
  );
};

// ------------------------------------------------------------------ recensione di esempio
export const Recensione: React.FC<{ p: { stelle: number; testo: string; autore?: string; quando?: string; etichetta?: string }; area: Area }> = ({ p, area }) => {
  const t = useT();
  const k = k01(t, 0.1, 0.3);
  return (
    <>
      <FondoMeta />
      <div style={{ position: "absolute", left: SAFE.l - 10, width: LARGO + 20, top: (area.top + area.bottom) / 2 - 190, opacity: k, transform: `scale(${0.92 + 0.08 * k})` }}>
        <div style={{ background: "#FFFFFF", borderRadius: 28, padding: "34px 36px", boxShadow: "0 30px 80px rgba(0,0,0,0.5)" }}>
          <div style={{ display: "flex", alignItems: "center", gap: 18, marginBottom: 18 }}>
            <div style={{ width: 70, height: 70, borderRadius: 35, background: "#C5CAE9", display: "flex", alignItems: "center", justifyContent: "center", fontSize: 32, fontWeight: 800, color: "#283593" }}>{(p.autore ?? "Cliente")[0]}</div>
            <div style={{ flex: 1 }}>
              <div style={{ fontSize: 34, fontWeight: 700, color: "#202124" }}>{p.autore ?? "Cliente"}</div>
              <div style={{ fontSize: 26, color: "#5F6368" }}>{p.quando ?? "2 settimane fa"}</div>
            </div>
            <Etichetta testo={p.etichetta ?? "esempio"} />
          </div>
          <div style={{ fontSize: 54, letterSpacing: 4, marginBottom: 12 }}>
            {Array.from({ length: 5 }).map((_, i) => (
              <span key={i} style={{ color: i < p.stelle ? "#FBBC04" : "#DADCE0", opacity: k01(t, 0.3 + i * 0.08, 0.15) }}>
                ★
              </span>
            ))}
          </div>
          <div style={{ fontSize: 44, fontWeight: 600, color: "#202124", lineHeight: 1.25 }}>{p.testo}</div>
        </div>
      </div>
    </>
  );
};

// ------------------------------------------------------------------ icone di settori
const ICONE: Record<string, React.ReactNode> = {
  estetica: (
    <>
      <path d="M12 3c2.5 3 2.5 6 0 9-2.5-3-2.5-6 0-9z" />
      <path d="M12 12c-3.5 0-7-2-8-5 3.5-.5 6.5 1 8 5zM12 12c3.5 0 7-2 8-5-3.5-.5-6.5 1-8 5z" />
      <path d="M12 12v9" />
    </>
  ),
  palestra: (
    <>
      <path d="M6 7v10M18 7v10M3 9.5v5M21 9.5v5M6 12h12" />
    </>
  ),
  officina: (
    <>
      <path d="M14.7 6.3a4 4 0 0 0-5.4 5.4L3 18l3 3 6.3-6.3a4 4 0 0 0 5.4-5.4l-2.6 2.6-2.4-.6-.6-2.4z" />
    </>
  ),
};
export const Icone: React.FC<{ p: { titolo?: string; voci: { icona: string; testo: string; appare?: number }[] }; area: Area }> = ({ p, area }) => {
  const t = useT();
  const n = p.voci.length;
  const w = (LARGO - (n - 1) * 30) / n;
  return (
    <>
      <FondoMeta />
      <div style={{ position: "absolute", left: SAFE.l, top: area.top, width: LARGO, height: area.bottom - area.top, display: "flex", flexDirection: "column", justifyContent: "center" }}>
        {p.titolo ? <div style={{ fontSize: 48, fontWeight: 800, color: C.text, marginBottom: 50 }}>{p.titolo}</div> : null}
        <div style={{ display: "flex", gap: 30 }}>
          {p.voci.map((v, i) => {
            const k = k01(t, v.appare ?? 0.2 + i * 0.4);
            return (
              <div key={i} style={{ width: w, opacity: k, transform: `translateY(${(1 - k) * 40}px)`, display: "flex", flexDirection: "column", alignItems: "center", gap: 20, padding: "34px 10px", borderRadius: 28, background: "rgba(255,255,255,0.05)", border: `2px solid ${C.line}` }}>
                <svg width={120} height={120} viewBox="0 0 24 24" fill="none" stroke={C.verde} strokeWidth={1.6} strokeLinecap="round" strokeLinejoin="round">
                  {ICONE[v.icona] ?? <circle cx="12" cy="12" r="8" />}
                </svg>
                <div style={{ fontSize: 38, fontWeight: 700, color: C.text, textAlign: "center", lineHeight: 1.15 }}>{v.testo}</div>
              </div>
            );
          })}
        </div>
      </div>
    </>
  );
};

// ------------------------------------------------------------------ finestra di contesto
type MsgC = { testo: string; da?: "utente" | "ai"; appare: number };
export const Contesto: React.FC<{
  p: { messaggi: MsgC[]; invii?: number[]; barra?: { appare: number; riempi?: [number, number] }; taglia?: { appare: number; n: number }; capienza?: number; perdi?: { appare: number; indice: number }; etichetta_modello?: string };
  area: Area;
}> = ({ p, area }) => {
  const t = useT();
  const xChat = SAFE.l - 20, wChat = 560;
  const xMod = xChat + wChat + 70, wMod = VW - SAFE.r - xMod + 30;
  const top = area.top + 10;
  const hBox = area.bottom - top - (p.barra ? 130 : 20);
  const tagliati = p.taglia && t >= p.taglia.appare ? p.taglia.n : 0;
  const kTaglio = p.taglia ? interpolate(t, [p.taglia.appare, p.taglia.appare + 0.8], [0, 1], clamp) : 0;
  const vis = p.messaggi.filter((m) => t >= m.appare);
  // volo della chat verso il modello a ogni invio
  const invii = p.invii ?? p.messaggi.filter((m) => m.da !== "ai").map((m) => m.appare + 0.15);
  const ultimo = invii.filter((x) => t >= x).pop();
  const kVolo = ultimo !== undefined ? interpolate(t, [ultimo, ultimo + 0.7], [0, 1], { ...clamp, easing: easeIO }) : 1;
  const nCar = vis.reduce((n, m, i) => n + m.testo.length * (i < tagliati ? 1 - 0.7 * kTaglio : 1), 0);
  const pieno = p.barra ? Math.min(1, nCar / (p.capienza ?? 220)) * interpolate(t, [p.barra.appare, p.barra.appare + 0.6], [0, 1], clamp) : 0;
  const kB = p.barra ? k01(t, p.barra.appare) : 0;
  return (
    <>
      <FondoMeta />
      {/* chat */}
      <div style={{ position: "absolute", left: xChat, top, width: wChat, height: hBox, borderRadius: 26, background: "rgba(255,255,255,0.05)", border: `2px solid ${C.line}`, overflow: "hidden" }}>
        <div style={{ height: 60, display: "flex", alignItems: "center", padding: "0 22px", fontSize: 26, fontWeight: 700, color: C.muted, borderBottom: `2px solid ${C.line}` }}>Chat</div>
        <div style={{ position: "absolute", left: 18, right: 18, top: 76, bottom: 18, display: "flex", flexDirection: "column", justifyContent: "flex-end", gap: 12 }}>
          {vis.map((m, i) => {
            const k = k01(t, m.appare, 0.2);
            const perso = p.perdi && i === p.perdi.indice && t >= p.perdi.appare;
            const vecchio = i < tagliati;
            const kP = perso ? interpolate(t, [p.perdi!.appare, p.perdi!.appare + 0.6], [1, 0], clamp) : 1;
            const op = k * (vecchio ? 1 - 0.6 * kTaglio : 1) * kP;
            return (
              <div key={i} style={{ alignSelf: m.da === "ai" ? "flex-start" : "flex-end", maxWidth: "88%", opacity: op, filter: vecchio && kTaglio > 0.3 ? "grayscale(1)" : undefined, transform: `translateY(${(1 - k) * 20}px)` }}>
                <div style={{ fontSize: 28, lineHeight: 1.25, padding: "12px 16px", borderRadius: 18, background: m.da === "ai" ? "rgba(255,255,255,0.10)" : "rgba(45,156,219,0.35)", color: C.text, textDecoration: perso ? "line-through" : undefined }}>{m.testo}</div>
              </div>
            );
          })}
        </div>
      </div>
      {/* chat in volo verso il modello */}
      {ultimo !== undefined && kVolo < 1 ? (
        <div style={{ position: "absolute", left: xChat + 60 + (xMod - xChat) * kVolo, top: top + hBox / 2 - 70, width: 200, height: 140, borderRadius: 18, border: `3px solid ${C.blu}`, background: "rgba(45,156,219,0.25)", opacity: 1 - kVolo * 0.6, transform: `scale(${1 - 0.5 * kVolo})`, display: "flex", flexDirection: "column", justifyContent: "center", gap: 8, padding: 16, boxSizing: "border-box" }}>
          {[0, 1, 2, 3].map((j) => (
            <div key={j} style={{ height: 12, borderRadius: 6, background: "rgba(255,255,255,0.6)", width: `${90 - j * 15}%` }} />
          ))}
        </div>
      ) : null}
      {/* modello */}
      <div style={{ position: "absolute", left: xMod, top: top + hBox / 2 - 130, width: wMod, height: 260, borderRadius: 30, background: "linear-gradient(150deg, rgba(61,220,151,0.25), rgba(45,156,219,0.18))", border: `3px solid ${C.verde}`, display: "flex", flexDirection: "column", alignItems: "center", justifyContent: "center", gap: 12, boxShadow: ultimo !== undefined && kVolo > 0.8 && kVolo < 1 ? "0 0 60px rgba(61,220,151,0.6)" : "none" }}>
        <svg width={90} height={90} viewBox="0 0 24 24" fill="none" stroke="#E9FFF5" strokeWidth={1.6} strokeLinecap="round" strokeLinejoin="round">
          <rect x="5" y="5" width="14" height="14" rx="3" />
          <path d="M9 9h6v6H9zM9 2v3M15 2v3M9 19v3M15 19v3M2 9h3M2 15h3M19 9h3M19 15h3" />
        </svg>
        <div style={{ fontSize: 40, fontWeight: 800, color: C.text }}>{p.etichetta_modello ?? "Modello"}</div>
        <div style={{ fontSize: 24, color: "#CFF5E4" }}>rilegge tutto ogni volta</div>
      </div>
      {/* barra della finestra di contesto */}
      {p.barra ? (
        <div style={{ position: "absolute", left: xChat, width: LARGO + 40, top: area.bottom - 110, opacity: kB }}>
          <div style={{ display: "flex", justifyContent: "space-between", fontSize: 30, fontWeight: 700, color: C.text, marginBottom: 12 }}>
            <span>Finestra di contesto</span>
            <span style={{ color: pieno > 0.85 ? C.rosso : C.verde }}>{Math.round(pieno * 100)}%</span>
          </div>
          <div style={{ height: 30, borderRadius: 15, background: "rgba(255,255,255,0.08)", overflow: "hidden", border: `2px solid ${C.line}` }}>
            <div style={{ width: `${pieno * 100}%`, height: "100%", background: pieno > 0.85 ? `linear-gradient(90deg, ${C.verde}, ${C.rosso})` : C.grad }} />
          </div>
        </div>
      ) : null}
    </>
  );
};


