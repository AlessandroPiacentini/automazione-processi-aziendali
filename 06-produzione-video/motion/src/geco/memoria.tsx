// Grafiche dedicate alla lezione sulla memoria (wiki LLM e sistemi RAG).
import React from "react";
import { interpolate, useCurrentFrame, useVideoConfig } from "remotion";
import { AREA, BaseProps, C, CorniceCamera, Entra, M, MONO, RETT_PIP, Sfondo, Titolo, vetro } from "./tema";
import { Icona } from "./icone";

const clamp = { extrapolateLeft: "clamp", extrapolateRight: "clamp" } as const;
const useS = () => {
  const f = useCurrentFrame();
  const { fps } = useVideoConfig();
  return { f, fps, s: f / fps };
};
const ARANCIO = "#FFB547";

const Cartella: React.FC<{ size?: number; colore?: string; aperta?: boolean }> = ({ size = 34, colore = C.blu, aperta }) => (
  <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke={colore} strokeWidth={1.9} strokeLinecap="round" strokeLinejoin="round">
    {aperta ? (
      <path d="M3 7.5V6a2 2 0 0 1 2-2h4l2 2h7a2 2 0 0 1 2 2v1.5M3.3 19.2 5.6 10.6A2 2 0 0 1 7.5 9.2H21a1 1 0 0 1 1 1.2l-2 8.2a2 2 0 0 1-1.9 1.4H5.2a2 2 0 0 1-1.9-1.8z" />
    ) : (
      <path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z" />
    )}
  </svg>
);

const Pill: React.FC<{ children: React.ReactNode; colore?: string; style?: React.CSSProperties }> = ({ children, colore = C.verde, style }) => (
  <div
    style={{
      display: "inline-flex",
      alignItems: "center",
      gap: 10,
      padding: "6px 16px",
      borderRadius: 999,
      fontSize: 22,
      fontWeight: 700,
      letterSpacing: 1.5,
      textTransform: "uppercase",
      color: colore,
      background: "rgba(255,255,255,0.04)",
      border: `1.5px solid ${colore}55`,
      ...style,
    }}
  >
    {children}
  </div>
);

/** Freccia orizzontale animata con pallino che scorre. */
const Freccia: React.FC<{ x1: number; y1: number; x2: number; y2: number; t: number; colore?: string; seme?: number }> = ({ x1, y1, x2, y2, t, colore = C.blu, seme = 0 }) => {
  const { f, fps } = useS();
  const p = interpolate(f, [t * fps, t * fps + 16], [0, 1], clamp);
  if (p <= 0) return null;
  const L = Math.hypot(x2 - x1, y2 - y1);
  const ang = Math.atan2(y2 - y1, x2 - x1);
  const xe = x1 + (x2 - x1) * p, ye = y1 + (y2 - y1) * p;
  const pt = (k: number) => `${x2 + Math.cos(ang + k) * 16},${y2 + Math.sin(ang + k) * 16}`;
  const ciclo = 2 * fps;
  const fase = p >= 1 ? ((f - t * fps - 16 + seme * 13) % ciclo) / ciclo : -1;
  return (
    <svg style={{ position: "absolute", inset: 0, overflow: "visible" }} width={1920} height={1080}>
      <line x1={x1} y1={y1} x2={x2} y2={y2} stroke="rgba(255,255,255,0.08)" strokeWidth={4} />
      <line x1={x1} y1={y1} x2={xe} y2={ye} stroke={colore} strokeWidth={4} strokeLinecap="round" />
      {p >= 0.98 ? <polygon points={`${pt(Math.PI * 0.8)} ${x2},${y2} ${pt(-Math.PI * 0.8)}`} fill={colore} /> : null}
      {fase >= 0 && L > 40 ? <circle cx={x1 + (x2 - x1) * fase} cy={y1 + (y2 - y1) * fase} r={6} fill="#E9FFF5" /> : null}
    </svg>
  );
};

// ============================================================ WikiAlbero
type NodoW = { id: string; testo: string; tipo: "root" | "cartella" | "file" | "allegato"; livello: number; sotto?: string; appare?: number };
type Passo = { id: string; appare: number; chiamata?: string };
export type WikiAlberoProps = BaseProps & {
  titolo: string;
  nodi: NodoW[];
  percorso?: Passo[];
  domanda?: { testo: string; appare: number };
  risposta?: { testo: string; appare: number };
  indice?: { file: string; righe: string[]; appare: number };
  token_per_passo?: number;
};

export const WikiAlbero: React.FC<WikiAlberoProps> = ({ titolo, kicker, pip, nodi, percorso = [], domanda, risposta, indice, token_per_passo = 900 }) => {
  const { s, f, fps } = useS();
  const rowH = Math.min(64, (1080 - 70 - M.top) / Math.max(nodi.length, 1));
  const x0 = M.x;
  const ind = 58;
  const treeW = 780;
  const visti = percorso.filter((p) => s >= p.appare);
  const corrente = visti.length ? visti[visti.length - 1].id : undefined;
  const visitati = new Set(visti.map((p) => p.id));
  const yDi = (i: number) => M.top + 10 + i * rowH;
  const idx: Record<string, number> = {};
  nodi.forEach((n, i) => (idx[n.id] = i));
  // pannello destro (sopra la camera)
  const px = x0 + treeW + 90;
  const pw = M.destra - px;
  const pyMax = pip ? RETT_PIP.y - 30 : 1080 - 70;
  const nChiamate = visti.length;
  const tokVal = nChiamate * token_per_passo;
  const tokAnim = Math.round(
    percorso.reduce((a, p) => a + interpolate(f, [p.appare * fps, p.appare * fps + 20], [0, token_per_passo], clamp), 0),
  );
  const conPannello = percorso.length > 0 || !!indice;
  return (
    <Sfondo>
      <Titolo kicker={kicker} testo={titolo} largo={AREA(pip).pieno.w} />
      {/* linee guida dell'albero */}
      <svg style={{ position: "absolute", inset: 0 }} width={1920} height={1080}>
        {nodi.map((n, i) => {
          if (n.livello === 0) return null;
          // padre = ultimo nodo precedente con livello minore
          let pi = i - 1;
          while (pi >= 0 && nodi[pi].livello >= n.livello) pi--;
          if (pi < 0) return null;
          const t = n.appare ?? 0;
          const p = interpolate(f, [t * fps, t * fps + 14], [0, 1], clamp);
          const xp = x0 + nodi[pi].livello * ind + 22;
          const yp = yDi(pi) + rowH / 2 + 18;
          const yc = yDi(i) + rowH / 2;
          const xc = x0 + n.livello * ind + 4;
          const acceso = visitati.has(n.id) && visitati.has(nodi[pi].id);
          return (
            <path
              key={n.id}
              d={`M${xp},${yp} L${xp},${yp + (yc - yp) * p} ${p >= 1 ? `L${xc},${yc}` : ""}`}
              fill="none"
              stroke={acceso ? C.verde : "rgba(255,255,255,0.16)"}
              strokeWidth={acceso ? 3.5 : 2.5}
              strokeLinecap="round"
            />
          );
        })}
      </svg>
      {nodi.map((n, i) => {
        const t = n.appare ?? 0;
        const vis = visitati.has(n.id);
        const cur = corrente === n.id;
        const glow = cur ? 0.5 + 0.5 * Math.sin(s * 4) : 0;
        const colIcona = n.tipo === "allegato" ? ARANCIO : n.tipo === "cartella" ? C.blu : C.verde;
        return (
          <div key={n.id} style={{ position: "absolute", left: x0 + n.livello * ind + 10, top: yDi(i) + 4, height: rowH - 8 }}>
            <Entra t={t} dx={-24} dy={0}>
              <div
                style={{
                  display: "flex",
                  alignItems: "center",
                  gap: 14,
                  height: rowH - 8,
                  padding: "0 20px 0 14px",
                  borderRadius: 16,
                  background: cur
                    ? "linear-gradient(100deg, rgba(61,220,151,0.28), rgba(45,156,219,0.12))"
                    : vis
                      ? "rgba(61,220,151,0.09)"
                      : "rgba(255,255,255,0.035)",
                  border: cur ? `2px solid ${C.verde}` : `1.5px solid ${vis ? "rgba(61,220,151,0.35)" : "rgba(255,255,255,0.08)"}`,
                  boxShadow: cur ? `0 0 ${24 + glow * 26}px rgba(61,220,151,${0.25 + glow * 0.2})` : "none",
                }}
              >
                {n.tipo === "cartella" || n.tipo === "root" ? (
                  n.tipo === "root" ? (
                    <Icona nome="libro" size={32} colore={C.verde} spessore={2} />
                  ) : (
                    <Cartella size={32} colore={colIcona} aperta={vis} />
                  )
                ) : (
                  <Icona nome="file" size={30} colore={colIcona} spessore={2} />
                )}
                <div style={{ fontFamily: MONO, fontSize: Math.min(30, rowH * 0.48), fontWeight: 600, whiteSpace: "nowrap" }}>{n.testo}</div>
                {n.sotto ? <div style={{ fontSize: Math.min(24, rowH * 0.38), color: C.muted, whiteSpace: "nowrap" }}>{n.sotto}</div> : null}
              </div>
            </Entra>
          </div>
        );
      })}
      {conPannello ? (
        <div style={{ position: "absolute", left: px, top: M.top + 10, width: pw, height: pyMax - M.top - 10, display: "flex", flexDirection: "column", gap: 16 }}>
          {indice ? (
            <Entra t={indice.appare} dy={20}>
              <div style={{ ...vetro, borderRadius: 22, padding: "18px 24px" }}>
                <div style={{ display: "flex", alignItems: "center", gap: 12, marginBottom: 10 }}>
                  <Icona nome="file" size={28} colore={C.verde} spessore={2} />
                  <div style={{ fontFamily: MONO, fontSize: 26, fontWeight: 600, color: C.verde }}>{indice.file}</div>
                </div>
                {indice.righe.map((r, k) => (
                  <Entra key={k} t={indice.appare + 0.3 + k * 0.25} dy={8}>
                    <div style={{ fontFamily: MONO, fontSize: 24, lineHeight: 1.55, color: r.startsWith("#") ? C.text : C.muted, fontWeight: r.startsWith("#") ? 600 : 400 }}>{r}</div>
                  </Entra>
                ))}
              </div>
            </Entra>
          ) : null}
          {domanda ? (
            <Entra t={domanda.appare} dy={20}>
              <div style={{ display: "flex", gap: 14, alignItems: "center" }}>
                <div style={{ color: C.blu, display: "flex" }}>
                  <Icona nome="utente" size={40} spessore={2} />
                </div>
                <div style={{ ...vetro, borderRadius: 20, padding: "14px 22px", fontSize: 32, fontWeight: 650 }}>{domanda.testo}</div>
              </div>
            </Entra>
          ) : null}
          {percorso.length ? (
            <div style={{ ...vetro, borderRadius: 22, padding: "16px 22px", opacity: interpolate(f, [percorso[0].appare * fps - 10, percorso[0].appare * fps], [0, 1], clamp) }}>
              <div style={{ display: "flex", justifyContent: "space-between", alignItems: "center", marginBottom: 10 }}>
                <Pill>
                  <Icona nome="strumento" size={20} spessore={2.2} /> Chiamate al tool
                </Pill>
                <div style={{ fontSize: 44, fontWeight: 800, backgroundImage: C.grad, WebkitBackgroundClip: "text", color: "transparent" }}>{nChiamate}</div>
              </div>
              {percorso.map((p, k) =>
                s >= p.appare ? (
                  <Entra key={k} t={p.appare} dy={10}>
                    <div style={{ fontFamily: MONO, fontSize: 24, lineHeight: 1.6, color: k === nChiamate - 1 ? C.text : C.muted }}>
                      <span style={{ color: C.verde }}>{k + 1}.</span> {p.chiamata ?? `leggi_memoria("${nodi[idx[p.id]]?.testo ?? p.id}")`}
                    </div>
                  </Entra>
                ) : null,
              )}
              <div style={{ marginTop: 12, display: "flex", alignItems: "center", gap: 14 }}>
                <div style={{ fontSize: 22, color: C.muted, width: 150 }}>Token letti</div>
                <div style={{ flex: 1, height: 12, borderRadius: 6, background: "rgba(255,255,255,0.08)", overflow: "hidden" }}>
                  <div style={{ width: `${Math.min(100, (tokAnim / (percorso.length * token_per_passo)) * 100)}%`, height: "100%", background: `linear-gradient(90deg, ${C.verde}, ${ARANCIO})` }} />
                </div>
                <div style={{ fontFamily: MONO, fontSize: 24, width: 110, textAlign: "right" }}>~{tokVal ? tokAnim.toLocaleString("it-IT") : 0}</div>
              </div>
            </div>
          ) : null}
          {risposta ? (
            <Entra t={risposta.appare} dy={20}>
              <div style={{ display: "flex", gap: 14, alignItems: "center", justifyContent: "flex-end" }}>
                <div style={{ borderRadius: 20, padding: "14px 22px", fontSize: 30, fontWeight: 650, background: C.grad, color: C.ink }}>{risposta.testo}</div>
                <div style={{ color: C.verde, display: "flex" }}>
                  <Icona nome="modello" size={40} spessore={2} />
                </div>
              </div>
            </Entra>
          ) : null}
        </div>
      ) : null}
      <CorniceCamera attiva={pip} />
    </Sfondo>
  );
};

// ============================================================ Embedding
const DENSO = [0.12, -0.48, 0.33, 0.91, -0.27, 0.05, -0.66, 0.41, 0.18, -0.09, 0.74, -0.35, 0.22, -0.81, 0.57, 0.14, -0.43, 0.29];
const SPARSO = [0, 0, 0, 0.92, 0, 0, 0, 0, 0, 0, 0.47, 0, 0, 0, 0, 0.68, 0, 0];

const Vettore: React.FC<{ valori: number[]; t: number; x: number; y: number; w: number; etichetta: string; colore: string; sotto?: string }> = ({ valori, t, x, y, w, etichetta, colore, sotto }) => {
  const { f, fps } = useS();
  const n = valori.length;
  const lab = 230;
  const gap = 8;
  const cw = (w - lab - gap * (n - 1)) / n;
  const hBar = 86;
  const pE = interpolate(f, [t * fps - 8, t * fps + 6], [0, 1], clamp);
  return (
    <div style={{ position: "absolute", left: x, top: y, width: w, opacity: pE }}>
      <div style={{ position: "absolute", left: 0, top: 6, width: lab - 20 }}>
        <div style={{ fontSize: 34, fontWeight: 800, color: colore }}>{etichetta}</div>
        {sotto ? <div style={{ fontSize: 22, color: C.muted, marginTop: 4, lineHeight: 1.25 }}>{sotto}</div> : null}
      </div>
      <div style={{ position: "absolute", left: lab - 26, top: 0, fontSize: 120, fontWeight: 200, lineHeight: "130px", color: "rgba(255,255,255,0.35)" }}>[</div>
      {valori.map((v, i) => {
        const ti = t + 0.08 * i;
        const p = interpolate(f, [ti * fps, ti * fps + 10], [0, 1], clamp);
        const zero = v === 0;
        return (
          <div key={i} style={{ position: "absolute", left: lab + i * (cw + gap), top: 0, width: cw, height: 140, opacity: 0.25 + 0.75 * p }}>
            <div style={{ position: "absolute", left: 0, right: 0, top: 0, height: hBar, display: "flex", alignItems: "flex-end", justifyContent: "center" }}>
              <div
                style={{
                  width: cw * 0.62,
                  height: Math.max(3, Math.abs(v) * hBar * p),
                  borderRadius: 5,
                  background: zero ? "rgba(255,255,255,0.18)" : v > 0 ? colore : C.blu,
                  opacity: zero ? 0.6 : 1,
                }}
              />
            </div>
            <div
              style={{
                position: "absolute",
                top: hBar + 10,
                left: -4,
                right: -4,
                textAlign: "center",
                fontFamily: MONO,
                fontSize: Math.min(20, cw * 0.36),
                color: zero ? "rgba(255,255,255,0.35)" : C.text,
              }}
            >
              {p > 0.5 ? (zero ? "0" : v.toFixed(2)) : "·"}
            </div>
          </div>
        );
      })}
      <div style={{ position: "absolute", left: lab + n * (cw + gap) - 4, top: 0, fontSize: 120, fontWeight: 200, lineHeight: "130px", color: "rgba(255,255,255,0.35)" }}>]</div>
    </div>
  );
};

export type EmbeddingProps = BaseProps & {
  titolo: string;
  testo: string;
  t_testo?: number;
  t_modello?: number;
  denso?: { appare: number; etichetta?: string; sotto?: string };
  sparso?: { appare: number; etichetta?: string; sotto?: string };
  nota?: { testo: string; appare: number };
};

export const Embedding: React.FC<EmbeddingProps> = ({ titolo, kicker, pip, testo, t_testo = 0.4, t_modello = 1.2, denso, sparso, nota }) => {
  const y1 = M.top + 20;
  const hBox = 110;
  const wTesto = 700;
  const xMod = M.x + wTesto + 120;
  const wMod = 600;
  const wV = M.destra - M.x;
  const yD = y1 + hBox + 70;
  const yS = yD + 170;
  return (
    <Sfondo>
      <Titolo kicker={kicker} testo={titolo} largo={AREA(pip).pieno.w} />
      <div style={{ position: "absolute", left: M.x, top: y1, width: wTesto, height: hBox }}>
        <Entra t={t_testo} dx={-30} dy={0}>
          <div style={{ ...vetro, height: hBox, boxSizing: "border-box", borderRadius: 22, padding: "0 26px", display: "flex", alignItems: "center", gap: 18 }}>
            <Icona nome="testo" size={40} colore={C.muted} spessore={2} />
            <div style={{ fontSize: 30, fontWeight: 600, lineHeight: 1.2, fontStyle: "italic" }}>“{testo}”</div>
          </div>
        </Entra>
      </div>
      <Freccia x1={M.x + wTesto + 14} y1={y1 + hBox / 2} x2={xMod - 14} y2={y1 + hBox / 2} t={t_modello - 0.2} />
      <div style={{ position: "absolute", left: xMod, top: y1, width: wMod, height: hBox }}>
        <Entra t={t_modello} dy={20}>
          <div
            style={{
              height: hBox,
              boxSizing: "border-box",
              borderRadius: 22,
              padding: "0 26px",
              display: "flex",
              alignItems: "center",
              gap: 18,
              background: "linear-gradient(150deg, rgba(61,220,151,0.26), rgba(45,156,219,0.16))",
              border: `2px solid ${C.verde}`,
            }}
          >
            <Icona nome="modello" size={50} colore="#E9FFF5" spessore={1.9} />
            <div>
              <div style={{ fontSize: 34, fontWeight: 800 }}>Modello di embedding</div>
              <div style={{ fontSize: 22, color: "#CFF5E4" }}>testo → lista di numeri</div>
            </div>
          </div>
        </Entra>
      </div>
      {denso ? (
        <>
          <Freccia x1={xMod + wMod / 2} y1={y1 + hBox + 8} x2={xMod + wMod / 2} y2={yD - 8} t={Math.max(denso.appare, t_modello) + 0.1} colore={C.verde} />
          <Vettore valori={DENSO} t={denso.appare} x={M.x} y={yD} w={wV} etichetta={denso.etichetta ?? "Vettore"} sotto={denso.sotto} colore={C.verde} />
        </>
      ) : null}
      {sparso ? <Vettore valori={SPARSO} t={sparso.appare} x={M.x} y={yS} w={pip ? RETT_PIP.x - 40 - M.x : wV} etichetta={sparso.etichetta ?? "Sparso"} sotto={sparso.sotto} colore={ARANCIO} /> : null}
      {nota ? (
        <div style={{ position: "absolute", left: M.x, top: yS + 170, width: (pip ? RETT_PIP.x - 60 : M.destra) - M.x }}>
          <Entra t={nota.appare} dy={16}>
            <div style={{ fontSize: 30, color: C.muted, lineHeight: 1.3 }}>{nota.testo}</div>
          </Entra>
        </div>
      ) : null}
      <CorniceCamera attiva={pip} />
    </Sfondo>
  );
};

// ============================================================ SpazioVettori
type Doc = { id: string; testo: string; ang: number; r?: number; giusto?: boolean };
export type SpazioVettoriProps = BaseProps & {
  titolo: string;
  documenti: Doc[];
  t_documenti?: number;
  domanda: { testo: string; ang: number; appare: number; vettore?: number };
  t_coseno?: number;
  t_ranking?: number;
  top?: number;
  t_modello?: number;
  rerank?: { appare: number; ordine: string[] };
  nota?: { testo: string; appare: number };
};

export const SpazioVettori: React.FC<SpazioVettoriProps> = ({
  titolo,
  kicker,
  pip,
  documenti,
  t_documenti = 0.5,
  domanda,
  t_coseno = 3,
  t_ranking = 4,
  top = 3,
  t_modello,
  rerank,
  nota,
}) => {
  const { s, f, fps } = useS();
  // piano: quadrante in alto a destra dell'origine
  const ox = M.x + 50,
    oy = 1080 - 90;
  const R = Math.min(oy - (M.top + 20), 700);
  const rad = (d: number) => (d * Math.PI) / 180;
  const tip = (ang: number, r = 0.92) => [ox + Math.cos(rad(ang)) * R * r, oy - Math.sin(rad(ang)) * R * r];
  const sim = (d: Doc) => Math.cos(rad(Math.min(88, Math.abs(d.ang - domanda.ang) * 2.2)));
  const ordSim = [...documenti].sort((a, b) => sim(b) - sim(a));
  const ordRe = rerank ? rerank.ordine.map((id) => documenti.find((d) => d.id === id)!).filter(Boolean) : ordSim;
  const pRe = rerank ? interpolate(f, [rerank.appare * fps, rerank.appare * fps + 24], [0, 1], clamp) : 0;
  const tQ = domanda.vettore ?? domanda.appare;
  const pQ = interpolate(f, [tQ * fps, tQ * fps + 18], [0, 1], clamp);
  const pCos = interpolate(f, [t_coseno * fps, t_coseno * fps + 30], [0, 1], clamp);
  const [qx, qy] = tip(domanda.ang, 0.98);
  // pannello ranking
  const px = ox + R + 70;
  const pw = M.destra - px;
  const pyTop = M.top + 10;
  const rowH = 74;
  const pyMax = pip ? RETT_PIP.y - 20 : 1080 - 70;
  const topSet = new Set((pRe >= 1 ? ordRe : ordSim).slice(0, top).map((d) => d.id));
  return (
    <Sfondo>
      <Titolo kicker={kicker} testo={titolo} largo={AREA(pip).pieno.w} />
      <svg style={{ position: "absolute", inset: 0, overflow: "visible" }} width={1920} height={1080}>
        <defs>
          <filter id="bq" x="-50%" y="-50%" width="200%" height="200%">
            <feGaussianBlur stdDeviation="5" />
          </filter>
        </defs>
        {/* assi */}
        <line x1={ox} y1={oy} x2={ox + R + 20} y2={oy} stroke="rgba(255,255,255,0.25)" strokeWidth={2} />
        <line x1={ox} y1={oy} x2={ox} y2={oy - R - 20} stroke="rgba(255,255,255,0.25)" strokeWidth={2} />
        <path d={`M${ox + R},${oy} A${R},${R} 0 0 0 ${ox},${oy - R}`} fill="none" stroke="rgba(255,255,255,0.07)" strokeWidth={2} strokeDasharray="6 10" />
        {documenti.map((d, i) => {
          const t = t_documenti + i * 0.25;
          const p = interpolate(f, [t * fps, t * fps + 14], [0, 1], clamp);
          if (p <= 0) return null;
          const [x, y] = tip(d.ang, (d.r ?? 0.9) * p);
          const inTop = s >= t_ranking && topSet.has(d.id);
          const col = d.giusto && s >= t_ranking ? ARANCIO : inTop ? C.verde : "rgba(174,185,203,0.75)";
          return (
            <g key={d.id}>
              <line x1={ox} y1={oy} x2={x} y2={y} stroke={col} strokeWidth={inTop ? 4 : 3} strokeLinecap="round" opacity={0.9} />
              <circle cx={x} cy={y} r={inTop ? 10 : 8} fill={col} />
            </g>
          );
        })}
        {pQ > 0 ? (
          <g>
            <line x1={ox} y1={oy} x2={ox + (qx - ox) * pQ} y2={oy + (qy - oy) * pQ} stroke="#E9FFF5" strokeWidth={9} opacity={0.35} filter="url(#bq)" />
            <line x1={ox} y1={oy} x2={ox + (qx - ox) * pQ} y2={oy + (qy - oy) * pQ} stroke="#FFFFFF" strokeWidth={5} strokeLinecap="round" strokeDasharray="14 8" />
            <circle cx={ox + (qx - ox) * pQ} cy={oy + (qy - oy) * pQ} r={11} fill="#FFFFFF" />
          </g>
        ) : null}
        {/* archi del coseno verso i più vicini */}
        {pCos > 0
          ? ordSim.slice(0, top).map((d, k) => {
              const rr = 150 + k * 46;
              const a1 = rad(domanda.ang), a2 = rad(d.ang);
              const am = a1 + (a2 - a1) * pCos;
              const p1 = [ox + Math.cos(a1) * rr, oy - Math.sin(a1) * rr];
              const p2 = [ox + Math.cos(am) * rr, oy - Math.sin(am) * rr];
              const sweep = a2 > a1 ? 0 : 1;
              return (
                <path key={d.id} d={`M${p1[0]},${p1[1]} A${rr},${rr} 0 0 ${sweep} ${p2[0]},${p2[1]}`} fill="none" stroke={C.verde} strokeWidth={3} opacity={0.8} />
              );
            })
          : null}
        <circle cx={ox} cy={oy} r={7} fill={C.text} />
      </svg>
      {/* etichette sui vettori */}
      {documenti.map((d, i) => {
        const t = t_documenti + i * 0.25 + 0.2;
        const [x, y] = tip(d.ang, d.r ?? 0.9);
        const sx = x + 16;
        return (
          <div key={d.id} style={{ position: "absolute", left: sx, top: y - 20, whiteSpace: "nowrap" }}>
            <Entra t={t} dy={0} dx={-10}>
              <div style={{ fontSize: 22, fontWeight: 600, color: d.giusto && s >= t_ranking ? ARANCIO : C.muted, background: "rgba(10,16,28,0.75)", padding: "2px 8px", borderRadius: 8 }}>
                {d.testo}
              </div>
            </Entra>
          </div>
        );
      })}
      <div style={{ position: "absolute", left: ox + (qx - ox) * 0.55 + 22, top: oy + (qy - oy) * 0.55 + 4, whiteSpace: "nowrap", opacity: pQ }}>
        <div style={{ fontSize: 24, fontWeight: 800, color: C.ink, background: "#FFFFFF", padding: "4px 12px", borderRadius: 10 }}>domanda</div>
      </div>
      {pCos > 0.6 ? (
        <div style={{ position: "absolute", left: ox + 26, top: oy - 60, opacity: interpolate(pCos, [0.6, 1], [0, 1]) }}>
          <Pill>similarità del coseno</Pill>
        </div>
      ) : null}
      {/* pannello: domanda + classifica */}
      <div style={{ position: "absolute", left: px, top: pyTop, width: pw }}>
        <Entra t={domanda.appare} dy={16}>
          <div style={{ display: "flex", gap: 12, alignItems: "center" }}>
            <Icona nome="utente" size={36} colore={C.blu} spessore={2} />
            <div style={{ ...vetro, borderRadius: 18, padding: "10px 18px", fontSize: 28, fontWeight: 650 }}>{domanda.testo}</div>
          </div>
        </Entra>
      </div>
      {s >= t_ranking - 0.3
        ? ordSim.map((d, k) => {
            const kRe = ordRe.indexOf(d);
            const pos = k + (kRe - k) * pRe;
            const y = pyTop + 98 + pos * rowH;
            if (y + rowH > pyMax + 6) return null;
            const t = t_ranking + k * 0.18;
            const inTop = topSet.has(d.id);
            const sc = sim(d);
            return (
              <div key={d.id} style={{ position: "absolute", left: px, top: y, width: pw, height: rowH - 10 }}>
                <Entra t={t} dx={30} dy={0}>
                  <div
                    style={{
                      height: rowH - 10,
                      boxSizing: "border-box",
                      borderRadius: 16,
                      display: "flex",
                      alignItems: "center",
                      gap: 14,
                      padding: "0 16px",
                      background: inTop ? "linear-gradient(100deg, rgba(61,220,151,0.20), rgba(45,156,219,0.06))" : "rgba(255,255,255,0.035)",
                      border: d.giusto ? `2px solid ${ARANCIO}` : `1.5px solid ${inTop ? "rgba(61,220,151,0.5)" : "rgba(255,255,255,0.08)"}`,
                    }}
                  >
                    <div style={{ fontSize: 30, fontWeight: 800, width: 44, color: inTop ? C.verde : C.muted }}>#{Math.round(pos) + 1}</div>
                    <div style={{ flex: 1, fontSize: 25, fontWeight: 600, whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" }}>{d.testo}</div>
                    {d.giusto ? <div style={{ fontSize: 18, fontWeight: 800, color: C.ink, background: ARANCIO, padding: "3px 10px", borderRadius: 8 }}>QUELLA GIUSTA</div> : null}
                    <div style={{ fontFamily: MONO, fontSize: 24, color: inTop ? C.text : C.muted }}>{sc.toFixed(2)}</div>
                  </div>
                </Entra>
              </div>
            );
          })
        : null}
      {rerank && pRe > 0 ? (
        <div style={{ position: "absolute", left: px + pw - 200, top: pyTop + 54, opacity: pRe }}>
          <Pill colore={ARANCIO}>reranking</Pill>
        </div>
      ) : null}
      {t_modello !== undefined ? (
        <div style={{ position: "absolute", left: px, top: pyTop + 56, width: pw - 220 }}>
          <Entra t={t_modello} dy={10}>
            <div style={{ display: "inline-flex", alignItems: "center", gap: 10, fontSize: 21, fontWeight: 700, color: C.verde }}>
              <Icona nome="modello" size={30} colore={C.verde} spessore={2} />
              <span>i primi {top} → di nuovo testo → al modello</span>
            </div>
          </Entra>
        </div>
      ) : null}
      {nota ? (
        <div style={{ position: "absolute", left: px, top: pyMax - 70, width: pw }}>
          <Entra t={nota.appare} dy={14}>
            <div style={{ fontSize: 26, color: ARANCIO, fontWeight: 650, lineHeight: 1.25 }}>{nota.testo}</div>
          </Entra>
        </div>
      ) : null}
      <CorniceCamera attiva={pip} />
    </Sfondo>
  );
};

// ============================================================ RagFlusso (due corsie)
type PassoR = { testo: string; sotto?: string; icona?: string; appare?: number; evidenzia?: boolean };
type Corsia = { titolo: string; appare?: number; passi: PassoR[]; colore?: string };
export type RagFlussoProps = BaseProps & { titolo: string; corsie: Corsia[]; collegamento?: { da: [number, number]; a: [number, number]; appare: number; etichetta?: string } };

export const RagFlusso: React.FC<RagFlussoProps> = ({ titolo, kicker, pip, corsie, collegamento }) => {
  const nC = corsie.length;
  const top = M.top + 10;
  const yMax = pip ? RETT_PIP.y - 30 : 1080 - 70;
  const laneH = (yMax - top) / nC;
  const bh = Math.min(132, laneH - 70);
  const pos = (c: number, i: number) => {
    const n = corsie[c].passi.length;
    const gap = 70;
    const w = M.destra - M.x;
    const bw = Math.min(330, (w - gap * (n - 1)) / n);
    return { x: M.x + i * (bw + gap), y: top + c * laneH + 52, w: bw, h: bh };
  };
  return (
    <Sfondo>
      <Titolo kicker={kicker} testo={titolo} largo={AREA(pip).pieno.w} />
      {corsie.map((cs, c) => {
        const col = cs.colore ?? (c === 0 ? C.blu : C.verde);
        return (
          <React.Fragment key={c}>
            <div style={{ position: "absolute", left: M.x, top: top + c * laneH }}>
              <Entra t={cs.appare ?? 0.3} dy={10}>
                <Pill colore={col}>{cs.titolo}</Pill>
              </Entra>
            </div>
            {cs.passi.map((p, i) => {
              const P = pos(c, i);
              const t = p.appare ?? (cs.appare ?? 0.3) + 0.4 + i * 0.5;
              const ev = !!p.evidenzia;
              return (
                <React.Fragment key={i}>
                  {i > 0 ? (
                    <Freccia x1={pos(c, i - 1).x + pos(c, i - 1).w + 10} y1={P.y + P.h / 2} x2={P.x - 10} y2={P.y + P.h / 2} t={t - 0.2} colore={col} seme={i + c * 3} />
                  ) : null}
                  <div style={{ position: "absolute", left: P.x, top: P.y, width: P.w, height: P.h }}>
                    <Entra t={t} dy={18}>
                      <div
                        style={{
                          ...vetro,
                          height: P.h,
                          boxSizing: "border-box",
                          borderRadius: 22,
                          padding: "10px 16px",
                          display: "flex",
                          flexDirection: "column",
                          alignItems: "center",
                          justifyContent: "center",
                          textAlign: "center",
                          gap: 6,
                          background: ev ? "linear-gradient(150deg, rgba(61,220,151,0.26), rgba(45,156,219,0.16))" : vetro.background,
                          border: ev ? `2px solid ${C.verde}` : vetro.border,
                        }}
                      >
                        {p.icona ? <Icona nome={p.icona} size={40} colore={ev ? "#E9FFF5" : col} spessore={1.9} /> : null}
                        <div style={{ fontSize: P.w < 260 ? 26 : 30, fontWeight: 750, lineHeight: 1.1 }}>{p.testo}</div>
                        {p.sotto ? <div style={{ fontSize: 20, color: C.muted, lineHeight: 1.2 }}>{p.sotto}</div> : null}
                      </div>
                    </Entra>
                  </div>
                </React.Fragment>
              );
            })}
          </React.Fragment>
        );
      })}
      {collegamento
        ? (() => {
            const A = pos(collegamento.da[0], collegamento.da[1]);
            const B = pos(collegamento.a[0], collegamento.a[1]);
            const x1 = A.x + A.w / 2, y1 = A.y + A.h + 8;
            const x2 = B.x + B.w / 2, y2 = B.y - 8;
            return (
              <>
                {Math.abs(x1 - x2) < 4 ? (
                  <Freccia x1={x1} y1={y1} x2={x2} y2={y2} t={collegamento.appare} colore={C.verde} />
                ) : (
                  <>
                    <Freccia x1={x1} y1={y1} x2={x1} y2={(y1 + y2) / 2} t={collegamento.appare} colore={C.verde} />
                    <Freccia x1={x1} y1={(y1 + y2) / 2} x2={x2} y2={(y1 + y2) / 2} t={collegamento.appare + 0.3} colore={C.verde} />
                    <Freccia x1={x2} y1={(y1 + y2) / 2} x2={x2} y2={y2} t={collegamento.appare + 0.6} colore={C.verde} />
                  </>
                )}
                {collegamento.etichetta ? (
                  <div style={{ position: "absolute", left: Math.max(x1, x2) + 16, top: (y1 + y2) / 2 - 40 }}>
                    <Entra t={collegamento.appare + 0.3} dy={6}>
                      <div style={{ fontSize: 22, color: C.verde, fontWeight: 700 }}>{collegamento.etichetta}</div>
                    </Entra>
                  </div>
                ) : null}
              </>
            );
          })()
        : null}
      <CorniceCamera attiva={pip} />
    </Sfondo>
  );
};

