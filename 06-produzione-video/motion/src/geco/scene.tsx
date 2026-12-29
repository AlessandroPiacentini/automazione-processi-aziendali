import React from "react";
import { AbsoluteFill, interpolate, useCurrentFrame, useVideoConfig } from "remotion";
import {
  AREA,
  BaseProps,
  C,
  CorniceCamera,
  Entra,
  M,
  MONO,
  RETT_PIP,
  Sfondo,
  Titolo,
  Trasparente,
  adatta,
  larghezza,
  useAppare,
  vetro,
} from "./tema";
import { Icona, iconaPer } from "./icone";

type Voce = { testo: string; appare?: number; sotto?: string; icona?: string };

const useT = () => {
  const f = useCurrentFrame();
  const { fps } = useVideoConfig();
  return { f, fps, s: f / fps };
};
const clamp = { extrapolateLeft: "clamp", extrapolateRight: "clamp" } as const;

/** Bollino con numero, icona o spunta. */
const Badge: React.FC<{ size: number; icona?: string; numero?: number; acceso?: boolean }> = ({ size, icona, numero, acceso }) => (
  <div
    style={{
      width: size,
      height: size,
      minWidth: size,
      borderRadius: size * 0.3,
      background: acceso ? C.grad : "rgba(61,220,151,0.12)",
      border: acceso ? "none" : "1.5px solid rgba(61,220,151,0.35)",
      color: acceso ? C.ink : C.verde,
      display: "flex",
      alignItems: "center",
      justifyContent: "center",
      fontWeight: 800,
      fontSize: size * 0.44,
      boxShadow: acceso ? "0 0 30px rgba(61,220,151,0.35)" : "none",
    }}
  >
    {icona ? <Icona nome={icona} size={size * 0.56} spessore={2.1} /> : numero !== undefined ? numero : <Icona nome="check" size={size * 0.5} spessore={2.6} />}
  </div>
);

// ---------------------------------------------------------------- Punti
export type PuntiProps = BaseProps & { titolo: string; punti: Voce[]; numerati?: boolean };
export const Punti: React.FC<PuntiProps> = ({ titolo, punti, numerati, pip, kicker }) => {
  const { s, f, fps } = useT();
  const A = AREA(pip);
  const tApp = (i: number) => punti[i].appare ?? 0.6 + i * 0.5;
  const n = punti.length;
  let cur = -1;
  punti.forEach((_, i) => {
    if (s >= tApp(i)) cur = i;
  });
  const colW = pip ? A.sinistra.w : 1100;
  const gap = n > 4 ? 16 : 22;
  const h = Math.min(122, (A.sinistra.yMax - M.top - gap * (n - 1)) / n);
  const conIcone = punti.map((p) => iconaPer(p.testo, p.icona));
  const usaIcone = !numerati && punti.some((p) => p.icona);
  // pannello destro: contatore e barra di avanzamento
  const pxPan = pip ? RETT_PIP.x : M.x + colW + 90;
  const wPan = M.destra - pxPan;
  const pPan = useAppare(0.3, 24);
  return (
    <Sfondo>
      <Titolo kicker={kicker} testo={titolo} largo={A.pieno.w} />
      <div style={{ position: "absolute", left: M.x, top: M.top + 10, width: colW, display: "flex", flexDirection: "column", gap }}>
        {punti.map((p, i) => {
          const acceso = i === cur;
          const fs = adatta(p.testo, colW - h - 90, 46, 30, 2);
          return (
            <Entra key={i} t={tApp(i)} dx={-40} dy={0}>
              <div
                style={{
                  ...vetro,
                  minHeight: h,
                  boxSizing: "border-box",
                  borderRadius: 24,
                  padding: "0 30px 0 22px",
                  display: "flex",
                  alignItems: "center",
                  gap: 26,
                  border: acceso ? "1.5px solid rgba(61,220,151,0.55)" : vetro.border,
                  background: acceso
                    ? "linear-gradient(100deg, rgba(61,220,151,0.16), rgba(45,156,219,0.07) 60%, rgba(255,255,255,0.02))"
                    : vetro.background,
                  opacity: cur > i ? 0.78 : 1,
                }}
              >
                <Badge size={Math.min(68, h - 34)} numero={numerati ? i + 1 : undefined} icona={usaIcone ? conIcone[i] : undefined} acceso={acceso} />
                <div style={{ padding: "18px 0" }}>
                  <div style={{ fontSize: fs, fontWeight: 650, lineHeight: 1.18, letterSpacing: -0.4 }}>{p.testo}</div>
                  {p.sotto ? <div style={{ fontSize: 28, color: C.muted, marginTop: 6 }}>{p.sotto}</div> : null}
                </div>
              </div>
            </Entra>
          );
        })}
      </div>
      {n >= 2 ? (
        <div style={{ position: "absolute", left: pxPan, top: M.top + 20, width: wPan, opacity: cur >= 0 ? pPan : 0 }}>
          <div style={{ display: "flex", alignItems: "baseline", gap: 14, fontWeight: 800 }}>
            <div style={{ fontSize: 150, lineHeight: 1, backgroundImage: C.grad, WebkitBackgroundClip: "text", color: "transparent", letterSpacing: -4 }}>
              {String(Math.max(1, cur + 1)).padStart(2, "0")}
            </div>
            <div style={{ fontSize: 48, color: "rgba(255,255,255,0.28)" }}>/ {String(n).padStart(2, "0")}</div>
          </div>
          <div style={{ display: "flex", gap: 10, marginTop: 26 }}>
            {punti.map((_, i) => {
              const q = interpolate(f, [tApp(i) * fps, tApp(i) * fps + 14], [0, 1], clamp);
              return (
                <div key={i} style={{ flex: 1, height: 8, borderRadius: 4, background: "rgba(255,255,255,0.10)", overflow: "hidden" }}>
                  <div style={{ width: `${q * 100}%`, height: "100%", background: C.grad }} />
                </div>
              );
            })}
          </div>
        </div>
      ) : null}
      <CorniceCamera attiva={pip} />
    </Sfondo>
  );
};

// ---------------------------------------------------------------- Schema (blocchi e frecce)
export type SchemaProps = BaseProps & {
  titolo: string;
  nodi: { id: string; testo: string; sotto?: string; appare?: number; evidenzia?: boolean; icona?: string }[];
  archi?: { da: string; a: string; etichetta?: string; appare?: number }[];
  righe?: string[][];
  numerati?: boolean;
};
type Box = { x: number; y: number; w: number; h: number; r: number };
type Pt = [number, number];

const lunghezza = (pts: Pt[]) => pts.slice(1).reduce((a, p, i) => a + Math.hypot(p[0] - pts[i][0], p[1] - pts[i][1]), 0);
const puntoA = (pts: Pt[], d: number): Pt => {
  for (let i = 1; i < pts.length; i++) {
    const l = Math.hypot(pts[i][0] - pts[i - 1][0], pts[i][1] - pts[i - 1][1]);
    if (d <= l) return [pts[i - 1][0] + ((pts[i][0] - pts[i - 1][0]) * d) / l, pts[i - 1][1] + ((pts[i][1] - pts[i - 1][1]) * d) / l];
    d -= l;
  }
  return pts[pts.length - 1];
};
/** Percorso SVG con angoli arrotondati. */
const percorso = (pts: Pt[], r = 18) => {
  let d = `M${pts[0][0]},${pts[0][1]}`;
  for (let i = 1; i < pts.length - 1; i++) {
    const [x0, y0] = pts[i - 1], [x1, y1] = pts[i], [x2, y2] = pts[i + 1];
    const l1 = Math.hypot(x1 - x0, y1 - y0), l2 = Math.hypot(x2 - x1, y2 - y1);
    const rr = Math.min(r, l1 / 2, l2 / 2);
    const a: Pt = [x1 - ((x1 - x0) * rr) / l1, y1 - ((y1 - y0) * rr) / l1];
    const b: Pt = [x1 + ((x2 - x1) * rr) / l2, y1 + ((y2 - y1) * rr) / l2];
    d += ` L${a[0]},${a[1]} Q${x1},${y1} ${b[0]},${b[1]}`;
  }
  const z = pts[pts.length - 1];
  return d + ` L${z[0]},${z[1]}`;
};

export const Schema: React.FC<SchemaProps> = ({ titolo, nodi, archi = [], righe, pip, kicker, numerati }) => {
  const { f, fps } = useT();
  const A = AREA(pip);
  const grid = righe ?? [nodi.map((n) => n.id)];
  const nR = grid.length;
  const top = M.top + 30;
  // una riga: fascia a tutta larghezza sopra la camera; più righe: colonna sinistra a tutta altezza
  const area = nR === 1 ? A.pieno : A.sinistra;
  const yMax = nR === 1 ? A.pieno.yMax : A.sinistra.yMax - 20;
  const rowH = (yMax - top) / nR;
  const pos: Record<string, Box> = {};
  const rigaDi: Record<string, number> = {};
  grid.forEach((riga, r) => {
    const n = riga.length;
    const gap = n >= 4 ? 110 : 140;
    const bw = Math.min(400, (area.w - gap * (n - 1)) / n);
    const bh = Math.min(nR === 1 ? 230 : 180, rowH - (nR === 1 ? 0 : 110));
    const tot = n * bw + (n - 1) * gap;
    riga.forEach((id, c) => {
      pos[id] = { x: area.x + (area.w - tot) / 2 + c * (bw + gap), y: top + r * rowH + (rowH - bh) / 2, w: bw, h: bh, r };
      rigaDi[id] = r;
    });
  });
  // porte: distribuisce più frecce che escono/entrano dallo stesso lato
  const uscite: Record<string, string[]> = {};
  const entrate: Record<string, string[]> = {};
  archi.forEach((e, i) => {
    const a = pos[e.da], b = pos[e.a];
    if (!a || !b || a.r === b.r) return;
    const lato = b.r > a.r ? "b" : "t";
    (uscite[e.da + lato] ??= []).push(String(i));
    (entrate[e.a + (lato === "b" ? "t" : "b")] ??= []).push(String(i));
  });
  const porta = (box: Box, lista: string[] | undefined, i: number) => {
    if (!lista || lista.length < 2) return box.x + box.w / 2;
    const k = lista.indexOf(String(i));
    return box.x + (box.w * (k + 1)) / (lista.length + 1);
  };
  const tracce = archi.map((e, i) => {
    const a = pos[e.da], b = pos[e.a];
    if (!a || !b) return null;
    let pts: Pt[];
    if (a.r === b.r) {
      const destra = b.x > a.x;
      const y = a.y + a.h / 2;
      pts = destra ? [[a.x + a.w, y], [b.x - 4, y]] : [[a.x, y], [b.x + b.w + 4, y]];
    } else {
      const giu = b.r > a.r;
      const x1 = porta(a, uscite[e.da + (giu ? "b" : "t")], i);
      const x2 = porta(b, entrate[e.a + (giu ? "t" : "b")], i);
      const y1 = giu ? a.y + a.h : a.y;
      const y2 = giu ? b.y - 4 : b.y + b.h + 4;
      const ym = giu ? y1 + (y2 - y1) * 0.42 : y1 - (y1 - y2) * 0.66;
      pts = Math.abs(x1 - x2) < 2 ? [[x1, y1], [x2, y2]] : [[x1, y1], [x1, ym], [x2, ym], [x2, y2]];
    }
    return { pts, e, t: e.appare ?? 1 + i * 0.6 };
  });
  const tNodo = (n: (typeof nodi)[number], i: number) => n.appare ?? 0.6 + i * 0.6;
  const icone = nodi.map((n) => iconaPer(n.testo + " " + (n.sotto ?? ""), n.icona));
  return (
    <Sfondo>
      <Titolo kicker={kicker} testo={titolo} largo={A.pieno.w} />
      <svg style={{ position: "absolute", inset: 0 }} width={1920} height={1080}>
        <defs>
          <linearGradient id="gl" x1="0" x2="1" y1="0" y2="1">
            <stop offset="0" stopColor={C.verde} />
            <stop offset="1" stopColor={C.blu} />
          </linearGradient>
          <filter id="bagliore" x="-50%" y="-50%" width="200%" height="200%">
            <feGaussianBlur stdDeviation="6" />
          </filter>
        </defs>
        {tracce.map((tr, i) => {
          if (!tr) return null;
          const L = lunghezza(tr.pts);
          const p = interpolate(f, [tr.t * fps, tr.t * fps + 20], [0, 1], clamp);
          if (p <= 0) return null;
          const fine = tr.pts[tr.pts.length - 1], pen = tr.pts[tr.pts.length - 2];
          const ang = Math.atan2(fine[1] - pen[1], fine[0] - pen[0]);
          const punta = (k: number) => [fine[0] + Math.cos(ang + k) * 18, fine[1] + Math.sin(ang + k) * 18];
          const [p1, p2] = [punta(Math.PI * 0.82), punta(-Math.PI * 0.82)];
          // pallino che scorre lungo la freccia dopo che è comparsa
          const ciclo = 2.4 * fps;
          const fase = p >= 1 ? ((f - tr.t * fps - 20 + i * 11) % ciclo) / ciclo : -1;
          const dot = fase >= 0 ? puntoA(tr.pts, fase * L) : null;
          return (
            <g key={i}>
              <path d={percorso(tr.pts)} fill="none" stroke="rgba(255,255,255,0.10)" strokeWidth={4} />
              <path d={percorso(tr.pts)} fill="none" stroke={C.blu} strokeWidth={4} strokeLinecap="round" strokeDasharray={L} strokeDashoffset={L * (1 - p)} />
              {p >= 0.98 ? <path d={`M${p1[0]},${p1[1]} L${fine[0]},${fine[1]} L${p2[0]},${p2[1]} Z`} fill={C.blu} /> : null}
              {dot ? (
                <>
                  <circle cx={dot[0]} cy={dot[1]} r={11} fill={C.verde} opacity={0.5} filter="url(#bagliore)" />
                  <circle cx={dot[0]} cy={dot[1]} r={5.5} fill="#E9FFF5" />
                </>
              ) : null}
              {tr.e.etichetta ? (
                <text
                  x={(tr.pts[0][0] + fine[0]) / 2}
                  y={(tr.pts[0][1] + fine[1]) / 2 - 18}
                  fill={C.muted}
                  fontSize={26}
                  fontWeight={600}
                  textAnchor="middle"
                  opacity={p}
                >
                  {tr.e.etichetta}
                </text>
              ) : null}
            </g>
          );
        })}
      </svg>
      {nodi.map((n, i) => {
        const P = pos[n.id];
        if (!P) return null;
        const t = tNodo(n, i);
        const ev = !!n.evidenzia;
        const fsT = adatta(n.testo, P.w - 56, nR === 1 ? 40 : 36, 24, 2);
        const glow = ev ? 0.5 + 0.5 * Math.sin((f / fps) * 2.2) : 0;
        const ic = icone[i];
        const orizz = P.h < 150;
        return (
          <div key={n.id} style={{ position: "absolute", left: P.x, top: P.y, width: P.w, height: P.h }}>
            <Entra t={t} dy={24}>
              <div
                style={{
                  ...vetro,
                  width: P.w,
                  height: P.h,
                  boxSizing: "border-box",
                  borderRadius: 26,
                  padding: "14px 22px",
                  display: "flex",
                  flexDirection: orizz ? "row" : "column",
                  alignItems: "center",
                  justifyContent: "center",
                  gap: orizz ? 18 : 10,
                  textAlign: orizz ? "left" : "center",
                  background: ev
                    ? "linear-gradient(150deg, rgba(61,220,151,0.26), rgba(45,156,219,0.16))"
                    : vetro.background,
                  border: ev ? `2px solid ${C.verde}` : vetro.border,
                  boxShadow: ev ? `0 0 ${30 + glow * 30}px rgba(61,220,151,${0.22 + glow * 0.18}), 0 18px 50px rgba(0,0,0,0.35)` : vetro.boxShadow,
                  position: "relative",
                }}
              >
                {numerati ? (
                  <div
                    style={{
                      position: "absolute",
                      top: -16,
                      left: -16,
                      width: 40,
                      height: 40,
                      borderRadius: 20,
                      background: C.grad,
                      color: C.ink,
                      fontWeight: 800,
                      fontSize: 22,
                      display: "flex",
                      alignItems: "center",
                      justifyContent: "center",
                    }}
                  >
                    {i + 1}
                  </div>
                ) : null}
                {ic ? (
                  <div style={{ color: ev ? "#E9FFF5" : C.verde, opacity: 0.95, display: "flex" }}>
                    <Icona nome={ic} size={orizz ? 46 : 52} spessore={1.9} />
                  </div>
                ) : null}
                <div>
                  <div style={{ fontSize: fsT, fontWeight: 750, lineHeight: 1.1, letterSpacing: -0.4 }}>{n.testo}</div>
                  {n.sotto ? <div style={{ fontSize: Math.min(27, fsT * 0.66), color: ev ? "#CFF5E4" : C.muted, marginTop: 6, lineHeight: 1.2 }}>{n.sotto}</div> : null}
                </div>
              </div>
            </Entra>
          </div>
        );
      })}
      <CorniceCamera attiva={pip} />
    </Sfondo>
  );
};

// ---------------------------------------------------------------- Confronto
type Colonna = { titolo: string; punti: Voce[]; appare?: number; icona?: string };
export type ConfrontoProps = BaseProps & { titolo: string; sinistra: Colonna; destra: Colonna };
export const Confronto: React.FC<ConfrontoProps> = ({ titolo, sinistra, destra, pip, kicker }) => {
  const A = AREA(pip);
  const gapC = 130;
  const cw = (A.pieno.w - gapC) / 2;
  const top = M.top + 20;
  const hMax = A.pieno.yMax - top;
  const nMax = Math.max(sinistra.punti.length, destra.punti.length);
  const fsP = Math.min(36, (hMax - 150) / Math.max(1, nMax) / 1.75);
  const tVs = Math.min(sinistra.appare ?? 0.5, destra.appare ?? 0.9) + 0.3;
  const pVs = useAppare(tVs, 20);
  const col = (c: Colonna, k: number) => {
    const colore = k === 0 ? C.verde : C.blu;
    const t0 = c.appare ?? 0.5 + k * 0.4;
    const ic = iconaPer(c.titolo, c.icona) ?? (k === 0 ? "bandiera" : "modello");
    return (
      <Entra t={t0} dy={30}>
        <div
          style={{
            ...vetro,
            width: cw,
            minHeight: Math.min(hMax, 150 + nMax * fsP * 1.9),
            boxSizing: "border-box",
            borderRadius: 28,
            overflow: "hidden",
            border: `1.5px solid ${k === 0 ? "rgba(61,220,151,0.45)" : "rgba(45,156,219,0.5)"}`,
          }}
        >
          <div
            style={{
              display: "flex",
              alignItems: "center",
              gap: 20,
              padding: "26px 34px",
              background: k === 0 ? "rgba(61,220,151,0.12)" : "rgba(45,156,219,0.13)",
              borderBottom: `1.5px solid ${k === 0 ? "rgba(61,220,151,0.3)" : "rgba(45,156,219,0.3)"}`,
            }}
          >
            <div style={{ color: colore, display: "flex" }}>
              <Icona nome={ic} size={48} spessore={2} />
            </div>
            <div style={{ fontSize: 46, fontWeight: 800, color: colore, letterSpacing: -0.5 }}>{c.titolo}</div>
          </div>
          <div style={{ padding: "26px 34px" }}>
            {c.punti.map((p, i) => (
              <Entra key={i} t={p.appare ?? t0 + 0.4 + i * 0.4} dy={12}>
                <div style={{ fontSize: fsP, lineHeight: 1.28, marginBottom: fsP * 0.55, display: "flex", gap: 16, alignItems: "flex-start", fontWeight: 550 }}>
                  <div style={{ width: 12, height: 12, minWidth: 12, borderRadius: 6, background: colore, marginTop: fsP * 0.45 }} />
                  <span>{p.testo}</span>
                </div>
              </Entra>
            ))}
          </div>
        </div>
      </Entra>
    );
  };
  return (
    <Sfondo>
      <Titolo kicker={kicker} testo={titolo} largo={A.pieno.w} />
      <div style={{ position: "absolute", left: M.x, top, display: "flex", gap: gapC }}>
        {col(sinistra, 0)}
        {col(destra, 1)}
      </div>
      <div
        style={{
          position: "absolute",
          left: M.x + cw + gapC / 2 - 46,
          top: top + Math.min(hMax, 150 + nMax * fsP * 1.9) / 2 - 46,
          width: 92,
          height: 92,
          borderRadius: 46,
          background: C.ink,
          border: "2px solid rgba(255,255,255,0.18)",
          display: "flex",
          alignItems: "center",
          justifyContent: "center",
          fontSize: 32,
          fontWeight: 800,
          letterSpacing: 1,
          opacity: pVs,
          transform: `scale(${0.6 + 0.4 * pVs})`,
          backgroundImage: "linear-gradient(135deg, rgba(61,220,151,0.25), rgba(45,156,219,0.25))",
        }}
      >
        VS
      </div>
      <CorniceCamera attiva={pip} />
    </Sfondo>
  );
};

// ---------------------------------------------------------------- Codice (con colori della sintassi)
const KW = new Set([
  "def", "return", "import", "from", "if", "elif", "else", "for", "while", "in", "class", "try", "except", "with", "as", "and", "or", "not",
  "True", "False", "None", "async", "await", "raise", "lambda", "pass", "const", "let", "function", "true", "false", "null",
]);
const colora = (riga: string) => {
  const out: React.ReactNode[] = [];
  const re = /(#.*$|\/\/.*$)|("(?:[^"\\]|\\.)*"\s*:?|'(?:[^'\\]|\\.)*')|(\b\d+(?:\.\d+)?\b)|([A-Za-z_][A-Za-z0-9_]*)(\s*\()?|([{}[\](),:.=])/g;
  let last = 0;
  let m: RegExpExecArray | null;
  let k = 0;
  while ((m = re.exec(riga))) {
    if (m.index > last) out.push(riga.slice(last, m.index));
    const [tok] = m;
    let col: string | undefined;
    if (m[1]) col = "#6B7A93";
    else if (m[2]) col = /:\s*$/.test(m[2]) ? "#7CC4FA" : "#3DDC97";
    else if (m[3]) col = "#F2C94C";
    else if (m[4]) col = KW.has(m[4]) ? "#C792EA" : m[5] ? "#82AAFF" : undefined;
    else if (m[6]) col = "#8A97AD";
    out.push(
      <span key={k++} style={{ color: col, fontStyle: m[1] ? "italic" : undefined }}>
        {tok}
      </span>,
    );
    last = m.index + tok.length;
  }
  if (last < riga.length) out.push(riga.slice(last));
  return out;
};

export type CodiceProps = BaseProps & {
  titolo?: string;
  file?: string;
  codice: string;
  evidenzia?: { righe: [number, number]; appare?: number; nota?: string }[];
};
export const Codice: React.FC<CodiceProps> = ({ titolo, file, codice, evidenzia = [], pip, kicker }) => {
  const A = AREA(pip);
  const righe = codice.replace(/\t/g, "    ").split("\n");
  const { f, fps } = useT();
  const attiva = [...evidenzia].reverse().find((e) => f >= (e.appare ?? 0) * fps);
  const lmax = Math.max(...righe.map((r) => r.length), 10);
  const top = titolo ? M.top + 10 : 120;
  const w = A.sinistra.w;
  const hDisp = A.sinistra.yMax - top - 90;
  const fs = Math.max(18, Math.min(36, hDisp / righe.length / 1.5, (w - 150) / (lmax * 0.61)));
  const lh = fs * 1.5;
  const tA = attiva ? (attiva.appare ?? 0) * fps : 0;
  const pA = interpolate(f, [tA, tA + 10], [0, 1], clamp);
  const y0 = attiva ? (attiva.righe[0] - 1) * lh : 0;
  const hh = attiva ? (attiva.righe[1] - attiva.righe[0] + 1) * lh : 0;
  return (
    <Sfondo>
      {titolo ? <Titolo kicker={kicker} testo={titolo} largo={A.pieno.w} /> : null}
      <Entra t={0.3} style={{ position: "absolute", left: M.x, top, width: w }}>
        <div style={{ borderRadius: 24, background: "rgba(8,13,24,0.92)", border: "1.5px solid rgba(255,255,255,0.12)", overflow: "hidden", boxShadow: "0 24px 70px rgba(0,0,0,0.5)" }}>
          <div style={{ display: "flex", gap: 10, padding: "16px 22px", borderBottom: "1px solid rgba(255,255,255,0.08)", alignItems: "center", background: "rgba(255,255,255,0.03)" }}>
            {["#FF5F57", "#FEBC2E", "#28C840"].map((c) => (
              <div key={c} style={{ width: 14, height: 14, borderRadius: 7, background: c }} />
            ))}
            <div style={{ marginLeft: 16, fontSize: 22, color: C.muted, fontFamily: MONO, display: "flex", alignItems: "center", gap: 10 }}>
              <Icona nome="file" size={22} />
              {file ?? ""}
            </div>
          </div>
          <div style={{ position: "relative", padding: "22px 0", fontFamily: MONO, fontSize: fs, lineHeight: `${lh}px` }}>
            {attiva ? (
              <div
                style={{
                  position: "absolute",
                  left: 0,
                  right: 0,
                  top: 22 + y0,
                  height: hh,
                  background: "linear-gradient(90deg, rgba(61,220,151,0.18), rgba(45,156,219,0.06))",
                  borderLeft: `5px solid ${C.verde}`,
                  opacity: pA,
                }}
              />
            ) : null}
            {righe.map((r, i) => {
              const on = attiva && i + 1 >= attiva.righe[0] && i + 1 <= attiva.righe[1];
              return (
                <div key={i} style={{ position: "relative", display: "flex", padding: "0 30px", opacity: attiva && !on ? 1 - 0.55 * pA : 1, color: "#D6DEEB" }}>
                  <span style={{ color: on ? C.verde : "#4A5873", width: 50, flexShrink: 0, textAlign: "right", marginRight: 28 }}>{i + 1}</span>
                  <span style={{ whiteSpace: "pre" }}>{colora(r)}</span>
                </div>
              );
            })}
          </div>
        </div>
      </Entra>
      {attiva?.nota ? (
        <div
          style={{
            position: "absolute",
            left: (pip ? RETT_PIP.x : M.x + w + 60),
            top: top + 40,
            width: M.destra - (pip ? RETT_PIP.x : M.x + w + 60),
            fontSize: 34,
            fontWeight: 650,
            lineHeight: 1.3,
            opacity: pA,
          }}
        >
          <div style={{ height: 5, width: 80, background: C.grad, borderRadius: 3, marginBottom: 18 }} />
          {attiva.nota}
        </div>
      ) : null}
      <CorniceCamera attiva={pip} />
    </Sfondo>
  );
};

// ---------------------------------------------------------------- Sovrimpressioni (sfondo trasparente)
export type ParolaChiaveProps = BaseProps & { testo: string; sotto?: string; posizione?: "basso" | "alto"; icona?: string };
export const ParolaChiave: React.FC<ParolaChiaveProps> = ({ testo, sotto, posizione = "basso", icona }) => {
  const p = useAppare(0, 16);
  const { f, fps } = useT();
  const { durationInFrames } = useVideoConfig();
  const out = interpolate(f, [durationInFrames - 0.35 * fps, durationInFrames], [1, 0], clamp);
  const linea = useAppare(0.15, 22);
  const ic = icona ? iconaPer("", icona) : undefined;
  return (
    <Trasparente>
      <div
        style={{
          position: "absolute",
          left: 96,
          [posizione === "basso" ? "bottom" : "top"]: 130,
          transform: `translateX(${(1 - p) * -50}px)`,
          opacity: p * out,
          display: "flex",
          maxWidth: 1500,
        }}
      >
        <div
          style={{
            background: "rgba(8,13,24,0.88)",
            border: "1.5px solid rgba(255,255,255,0.12)",
            borderRadius: 22,
            padding: "24px 38px 26px 34px",
            boxShadow: "0 20px 60px rgba(0,0,0,0.45)",
            display: "flex",
            gap: 26,
            alignItems: "center",
            position: "relative",
            overflow: "hidden",
          }}
        >
          <div style={{ position: "absolute", left: 0, top: 0, bottom: 0, width: 8, background: C.grad }} />
          {ic ? (
            <div style={{ color: C.verde, display: "flex", marginLeft: 6 }}>
              <Icona nome={ic} size={56} spessore={2} />
            </div>
          ) : null}
          <div style={{ marginLeft: ic ? 0 : 8 }}>
            <div style={{ fontSize: 52, fontWeight: 800, letterSpacing: -0.6, lineHeight: 1.15 }}>{testo}</div>
            {sotto ? <div style={{ fontSize: 30, color: C.muted, marginTop: 6 }}>{sotto}</div> : null}
            <div style={{ height: 4, width: 140 * linea, background: C.grad, borderRadius: 2, marginTop: 14 }} />
          </div>
        </div>
      </div>
    </Trasparente>
  );
};

// ---------------------------------------------------------------- Sigla e chiusura
export type SiglaProps = BaseProps & { modulo?: string; titolo: string; sotto?: string };
export const Sigla: React.FC<SiglaProps> = ({ modulo, titolo, sotto }) => {
  const { f, fps } = useT();
  const { durationInFrames } = useVideoConfig();
  const out = interpolate(f, [durationInFrames - 0.5 * fps, durationInFrames], [1, 0], clamp);
  const linea = useAppare(0.2, 30);
  const mM = /modulo\s*(\d+)/i.exec(modulo ?? "");
  const mL = /lezione\s*(\d+)/i.exec(modulo ?? "");
  const codice = mM && mL ? `${mM[1]}.${mL[1]}` : mM ? mM[1] : "";
  const pc = useAppare(0.1, 40);
  return (
    <Sfondo>
      <AbsoluteFill style={{ opacity: out }}>
        {codice ? (
          <div
            style={{
              position: "absolute",
              right: 70,
              top: "50%",
              transform: `translateY(-50%) translateX(${(1 - pc) * 60}px)`,
              fontSize: 440,
              fontWeight: 800,
              letterSpacing: -16,
              lineHeight: 1,
              color: "transparent",
              WebkitTextStroke: "3px rgba(61,220,151,0.35)",
              opacity: pc,
            }}
          >
            {codice}
          </div>
        ) : null}
        <div style={{ position: "absolute", left: 160, top: 0, bottom: 0, display: "flex", flexDirection: "column", justifyContent: "center", maxWidth: codice ? 1000 : 1500 }}>
          <Entra t={0}>
            <div
              style={{
                display: "inline-flex",
                alignItems: "center",
                gap: 14,
                fontSize: 28,
                fontWeight: 700,
                letterSpacing: 5,
                color: C.verde,
                textTransform: "uppercase",
              }}
            >
              <div style={{ width: 12, height: 12, borderRadius: 6, background: C.grad }} />
              Italian AI Specialist{modulo ? ` · ${modulo}` : ""}
            </div>
          </Entra>
          <Entra t={0.25}>
            <div style={{ fontSize: titolo.length > 34 ? 88 : 100, fontWeight: 800, lineHeight: 1.04, marginTop: 22, letterSpacing: -2.2 }}>{titolo}</div>
          </Entra>
          <div style={{ height: 8, width: 300 * linea, background: C.grad, borderRadius: 4, marginTop: 38 }} />
          {sotto ? (
            <Entra t={0.6}>
              <div style={{ fontSize: 36, color: C.muted, marginTop: 30, fontWeight: 500 }}>{sotto}</div>
            </Entra>
          ) : null}
        </div>
      </AbsoluteFill>
    </Sfondo>
  );
};

export type ChiusuraProps = BaseProps & { testo: string; sotto?: string };
export const Chiusura: React.FC<ChiusuraProps> = ({ testo, sotto }) => {
  const m = /^prossima lezione:\s*(.+)$/i.exec(testo);
  const linea = useAppare(0.3, 26);
  return (
    <Sfondo>
      <AbsoluteFill style={{ justifyContent: "center", alignItems: "center", textAlign: "center" }}>
        {m ? (
          <Entra t={0} dy={12}>
            <div
              style={{
                display: "inline-flex",
                padding: "10px 24px",
                borderRadius: 999,
                background: "rgba(61,220,151,0.10)",
                border: "1.5px solid rgba(61,220,151,0.35)",
                color: C.verde,
                fontSize: 26,
                fontWeight: 700,
                letterSpacing: 4,
                textTransform: "uppercase",
              }}
            >
              Prossima lezione{sotto ? ` · ${sotto}` : ""}
            </div>
          </Entra>
        ) : null}
        <Entra t={0.15}>
          <div style={{ fontSize: 92, fontWeight: 800, maxWidth: 1500, marginTop: m ? 28 : 0, letterSpacing: -2, lineHeight: 1.05 }}>{m ? m[1] : testo}</div>
        </Entra>
        <div style={{ height: 6, width: 220 * linea, background: C.grad, borderRadius: 3, marginTop: 34 }} />
        {sotto && !m ? (
          <Entra t={0.4}>
            <div style={{ fontSize: 36, color: C.muted, marginTop: 26 }}>{sotto}</div>
          </Entra>
        ) : null}
        <Entra t={0.7}>
          <div style={{ fontSize: 26, fontWeight: 700, marginTop: 54, color: C.muted, letterSpacing: 4 }}>ITALIAN AI SPECIALIST · GE.CO. GROUP</div>
        </Entra>
      </AbsoluteFill>
    </Sfondo>
  );
};


// ---------------------------------------------------------------- Grafico a barre
export type GraficoProps = BaseProps & {
  titolo: string;
  unita?: string;
  barre: { etichetta: string; valore: number; appare?: number; evidenzia?: boolean }[];
  fonte?: string;
};
export const Grafico: React.FC<GraficoProps> = ({ titolo, unita = "", barre, fonte, pip, kicker }) => {
  const w = larghezza(pip);
  const max = Math.max(...barre.map((b) => b.valore)) || 1;
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();
  return (
    <Sfondo>
      <Titolo kicker={kicker} testo={titolo} largo={w} />
      <div style={{ position: "absolute", left: 120, top: 340, width: w, display: "flex", flexDirection: "column", gap: 26 }}>
        {barre.map((b, i) => {
          const t = b.appare ?? 0.7 + i * 0.45;
          const p = interpolate(frame, [t * fps, t * fps + 24], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp" });
          const ease = 1 - Math.pow(1 - p, 3);
          const val = b.valore * ease;
          return (
            <div key={i} style={{ opacity: Math.min(1, p * 3) }}>
              <div style={{ fontSize: 30, color: C.muted, marginBottom: 8 }}>{b.etichetta}</div>
              <div style={{ display: "flex", alignItems: "center", gap: 20 }}>
                <div
                  style={{
                    height: 46,
                    width: Math.max(8, (w - 220) * (b.valore / max) * ease),
                    borderRadius: 12,
                    background: b.evidenzia === false ? "rgba(255,255,255,0.18)" : C.grad,
                  }}
                />
                <div style={{ fontSize: 38, fontWeight: 800 }}>
                  {Number.isInteger(b.valore) ? Math.round(val).toLocaleString("it-IT") : val.toFixed(1).replace(".", ",")}
                  {unita}
                </div>
              </div>
            </div>
          );
        })}
      </div>
      {fonte ? <div style={{ position: "absolute", left: 120, bottom: 60, fontSize: 22, color: C.muted }}>Fonte: {fonte}</div> : null}
      <CorniceCamera attiva={pip} />
    </Sfondo>
  );
};

// ---------------------------------------------------------------- Numero grande
export type NumeroProps = BaseProps & { valore: number; prefisso?: string; suffisso?: string; etichetta: string; fonte?: string };
export const Numero: React.FC<NumeroProps> = ({ valore, prefisso = "", suffisso = "", etichetta, fonte, pip }) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();
  const p = interpolate(frame, [0.3 * fps, 1.5 * fps], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp" });
  const v = valore * (1 - Math.pow(1 - p, 3));
  const w = larghezza(pip);
  return (
    <Sfondo>
      <div style={{ position: "absolute", left: 120, top: 0, bottom: 0, width: w, display: "flex", flexDirection: "column", justifyContent: "center" }}>
        <div style={{ fontSize: 230, fontWeight: 800, lineHeight: 1, backgroundImage: C.grad, WebkitBackgroundClip: "text", color: "transparent" }}>
          {prefisso}
          {Number.isInteger(valore) ? Math.round(v).toLocaleString("it-IT") : v.toFixed(1).replace(".", ",")}
          {suffisso}
        </div>
        <Entra t={0.8}>
          <div style={{ fontSize: 52, fontWeight: 600, marginTop: 20, maxWidth: w }}>{etichetta}</div>
        </Entra>
        {fonte ? <div style={{ fontSize: 22, color: C.muted, marginTop: 30 }}>Fonte: {fonte}</div> : null}
      </div>
      <CorniceCamera attiva={pip} />
    </Sfondo>
  );
};

export type NomeTitoloProps = BaseProps & { nome: string; ruolo?: string };
export const NomeTitolo: React.FC<NomeTitoloProps> = ({ nome, ruolo }) => {
  const p = useAppare(0, 18);
  const q = useAppare(0.25, 18);
  return (
    <Trasparente>
      <div style={{ position: "absolute", left: 96, bottom: 120, opacity: p }}>
        <div style={{ background: "rgba(10,16,28,0.86)", padding: "18px 30px 18px 30px", borderRadius: 16, borderLeft: `8px solid ${C.verde}` }}>
          <div style={{ fontSize: 46, fontWeight: 800 }}>{nome}</div>
          {ruolo ? <div style={{ fontSize: 28, color: C.muted, marginTop: 2, opacity: q }}>{ruolo}</div> : null}
        </div>
      </div>
    </Trasparente>
  );
};

// ---------------------------------------------------------------- GitGrafo (rami e commit stile git)
type Ramo = { nome: string; colore?: string; appare?: number };
type CommitG = { id: string; ramo: number; col: number; testo?: string; padre?: string; merge?: string; appare?: number; evidenzia?: boolean };
export type GitGrafoProps = BaseProps & { titolo: string; rami: Ramo[]; commit: CommitG[]; nota?: { testo: string; appare?: number } };
export const GitGrafo: React.FC<GitGrafoProps> = ({ titolo, rami, commit, nota, pip, kicker }) => {
  const frame = useCurrentFrame();
  const { fps } = useVideoConfig();
  const w = larghezza(pip);
  const colori = [C.verde, C.blu, "#F2C94C", C.rosso];
  const col = (i: number) => rami[i]?.colore ?? colori[i % colori.length];
  const maxCol = Math.max(1, ...commit.map((c) => c.col));
  const x0 = 120 + 260;
  const x1 = 120 + w - 60;
  const step = (x1 - x0) / maxCol;
  const yR = (r: number) => 480 + r * 210;
  const P = (c: CommitG) => ({ x: x0 + c.col * step, y: yR(c.ramo) });
  const byId: Record<string, CommitG> = Object.fromEntries(commit.map((c) => [c.id, c]));
  const prog = (t: number, d = 16) => interpolate(frame, [t * fps, t * fps + d], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp" });
  // archi: dal padre esplicito o dal commit precedente sullo stesso ramo; più il secondo genitore (merge)
  const archi: { da: CommitG; a: CommitG }[] = [];
  commit.forEach((c, i) => {
    const prima = commit.slice(0, i).filter((p) => p.ramo === c.ramo).pop();
    const padre = c.padre ? byId[c.padre] : prima;
    if (padre) archi.push({ da: padre, a: c });
    if (c.merge && byId[c.merge]) archi.push({ da: byId[c.merge], a: c });
  });
  const tC = (c: CommitG, i: number) => c.appare ?? 0.8 + i * 0.7;
  const idx: Record<string, number> = Object.fromEntries(commit.map((c, i) => [c.id, i]));
  return (
    <Sfondo>
      <Titolo kicker={kicker} testo={titolo} largo={w} />
      {rami.map((r, i) => {
        const prim = commit.filter((c) => c.ramo === i).map((c) => tC(c, idx[c.id]));
        const t = r.appare ?? (prim.length ? Math.min(...prim) : 0.5);
        return (
          <div key={i} style={{ position: "absolute", left: 120, top: yR(i) - 26, opacity: prog(t), fontFamily: MONO, fontSize: 34, fontWeight: 700, color: col(i) }}>
            {r.nome}
          </div>
        );
      })}
      <svg style={{ position: "absolute", inset: 0 }} width={1920} height={1080}>
        {archi.map((e, i) => {
          const A = P(e.da), B = P(e.a);
          const t = tC(e.a, idx[e.a.id]) - 0.45;
          const p = prog(t, 14);
          const colore = col(e.da.ramo === e.a.ramo ? e.a.ramo : Math.max(e.da.ramo, e.a.ramo));
          const mx = (A.x + B.x) / 2;
          const d = A.y === B.y ? `M${A.x},${A.y} L${B.x},${B.y}` : `M${A.x},${A.y} C${mx},${A.y} ${mx},${B.y} ${B.x},${B.y}`;
          const len = Math.hypot(B.x - A.x, B.y - A.y) * 1.15;
          return <path key={i} d={d} fill="none" stroke={colore} strokeWidth={8} strokeLinecap="round" strokeDasharray={len} strokeDashoffset={len * (1 - p)} />;
        })}
        {commit.map((c, i) => {
          const { x, y } = P(c);
          const p = prog(tC(c, i), 10);
          const r = (c.merge || c.evidenzia ? 30 : 24) * (0.4 + 0.6 * p);
          return (
            <g key={c.id} opacity={p}>
              {c.merge || c.evidenzia ? <circle cx={x} cy={y} r={r + 12} fill="none" stroke={col(c.ramo)} strokeWidth={3} opacity={0.45} /> : null}
              <circle cx={x} cy={y} r={r} fill={C.ink} stroke={col(c.ramo)} strokeWidth={8} />
            </g>
          );
        })}
      </svg>
      {commit.map((c, i) =>
        c.testo ? (
          <div
            key={c.id}
            style={{
              position: "absolute",
              left: P(c).x - step / 2,
              width: step,
              top: c.ramo === 0 ? P(c).y - 96 : P(c).y + 48,
              textAlign: "center",
              fontSize: 30,
              fontWeight: c.merge ? 700 : 500,
              color: c.merge ? C.text : C.muted,
              opacity: prog(tC(c, i) + 0.2),
              lineHeight: 1.2,
            }}
          >
            {c.testo}
          </div>
        ) : null,
      )}
      {nota ? (
        <div style={{ position: "absolute", left: 120, top: 900, width: w, fontSize: 32, color: C.text, opacity: prog(nota.appare ?? 3) }}>
          {nota.testo}
        </div>
      ) : null}
      <CorniceCamera attiva={pip} />
    </Sfondo>
  );
};
