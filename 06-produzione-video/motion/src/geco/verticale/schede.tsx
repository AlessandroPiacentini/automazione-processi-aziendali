import React from "react";
import { Img, OffthreadVideo, interpolate, useCurrentFrame, useVideoConfig } from "remotion";
import { C, MONO } from "../tema";
import { CHIARO, FondoMeta, Kicker, LARGO, SAFE, VW, ease, easeIO, src, useProg, useT } from "./comuni";
import type { Scheda, Vista } from "./tipi";
import { Barre, Contesto, Foglio, Icone, Messaggi, Numerate, Recensione } from "./schede2";

/** Area utile della metà alta (px nella tela 1080x960). */
export type Area = { top: number; bottom: number };

const Box: React.FC<{ area: Area; children: React.ReactNode; centro?: boolean; style?: React.CSSProperties }> = ({ area, children, centro = true, style }) => (
  <div
    style={{
      position: "absolute",
      left: SAFE.l,
      width: LARGO,
      top: area.top,
      height: area.bottom - area.top,
      display: "flex",
      flexDirection: "column",
      justifyContent: centro ? "center" : "flex-start",
      ...style,
    }}
  >
    {children}
  </div>
);

const Spunta: React.FC<{ ok: boolean; size?: number }> = ({ ok, size = 56 }) => (
  <div
    style={{
      minWidth: size,
      height: size,
      borderRadius: size * 0.3,
      background: ok ? C.grad : "rgba(255,107,107,0.18)",
      border: ok ? "none" : `2px solid ${C.rosso}`,
      display: "flex",
      alignItems: "center",
      justifyContent: "center",
      boxSizing: "border-box",
    }}
  >
    <svg width={size * 0.5} height={size * 0.5} viewBox="0 0 24 24" fill="none" stroke={ok ? C.ink : C.rosso} strokeWidth={3.4} strokeLinecap="round" strokeLinejoin="round">
      {ok ? <path d="M4 12.5l5 5L20 6.5" /> : <path d="M6 6l12 12M18 6L6 18" />}
    </svg>
  </div>
);

const Cursore: React.FC<{ colore?: string; h?: number }> = ({ colore = C.verde, h = 40 }) => {
  const f = useCurrentFrame();
  return <span style={{ display: "inline-block", width: h * 0.42, height: h, marginLeft: 4, verticalAlign: "-0.15em", background: colore, opacity: Math.floor(f / 8) % 2 ? 0 : 1 }} />;
};

// ------------------------------------------------------------------ parola
const Parola: React.FC<{ p: Extract<Scheda, { tipo: "parola" }>["props"]; area: Area }> = ({ p, area }) => {
  const k = useProg(0, 0.45);
  const k2 = useProg(0.15, 0.6);
  const righe = p.testo.length > 11 ? 2 : 1;
  const lung = Math.max(...balance(p.testo, righe).map((r) => r.length));
  const fs = Math.min(250, Math.floor(LARGO / (0.62 * Math.max(lung, 2))));
  return (
    <>
      <FondoMeta chiaro={p.chiaro} />
      <Box area={area} style={{ alignItems: "center", textAlign: "center" }}>
        {p.sopra ? <div style={{ opacity: k2, fontSize: 44, fontWeight: 600, color: p.chiaro ? CHIARO.muted : C.muted, marginBottom: 10 }}>{p.sopra}</div> : null}
        <div
          style={{
            fontSize: fs,
            fontWeight: 800,
            lineHeight: 1.0,
            letterSpacing: -fs * 0.03,
            transform: `scale(${interpolate(k, [0, 1], [1.35, 1])})`,
            opacity: interpolate(k, [0, 0.4], [0, 1], { extrapolateRight: "clamp" }),
            ...(p.colore
              ? { color: p.colore }
              : { background: "linear-gradient(90deg,#3DDC97,#2D9CDB)", WebkitBackgroundClip: "text", backgroundClip: "text", color: "transparent" }),
            paddingBottom: fs * 0.08,
          }}
        >
          {balance(p.testo, righe).map((r, i) => (
            <div key={i}>{r}</div>
          ))}
        </div>
        {p.sotto ? (
          <div style={{ opacity: k2, transform: `translateY(${(1 - k2) * 20}px)`, fontSize: 44, fontWeight: 600, color: p.chiaro ? CHIARO.ink : C.text, marginTop: 18, lineHeight: 1.2 }}>
            {p.sotto}
          </div>
        ) : null}
      </Box>
    </>
  );
};

const balance = (t: string, n: number): string[] => {
  if (n < 2) return [t];
  const w = t.split(" ");
  if (w.length < 2) return [t];
  let best = 1, diff = 1e9;
  for (let i = 1; i < w.length; i++) {
    const d = Math.abs(w.slice(0, i).join(" ").length - w.slice(i).join(" ").length);
    if (d < diff) { diff = d; best = i; }
  }
  return [w.slice(0, best).join(" "), w.slice(best).join(" ")];
};

// ------------------------------------------------------------------ punti
const Punti: React.FC<{ p: Extract<Scheda, { tipo: "punti" }>["props"]; area: Area; dur: number }> = ({ p, area, dur }) => {
  const t = useT();
  const n = p.punti.length;
  const ogni = p.ogni ?? Math.max(0.35, Math.min(0.9, (dur - 0.8) / Math.max(1, n)));
  const fs = n > 4 ? 42 : 48;
  const ink = p.chiaro ? CHIARO.ink : C.text;
  return (
    <>
      <FondoMeta chiaro={p.chiaro} />
      <Box area={area}>
        <Kicker testo={p.kicker} />
        {p.titolo ? <div style={{ fontSize: 62, fontWeight: 800, lineHeight: 1.08, color: ink, marginBottom: 34, letterSpacing: -1 }}>{p.titolo}</div> : null}
        <div style={{ display: "flex", flexDirection: "column", gap: n > 4 ? 18 : 24 }}>
          {p.punti.map((x, i) => {
            const v = typeof x === "string" ? { testo: x } : x;
            const t0 = v.appare ?? 0.25 + i * ogni;
            const k = interpolate(t, [t0, t0 + 0.22], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp", easing: ease });
            const attivo = t >= t0 && (i === n - 1 || t < (typeof p.punti[i + 1] === "string" ? 0.25 + (i + 1) * ogni : ((p.punti[i + 1] as { appare?: number }).appare ?? 0.25 + (i + 1) * ogni)));
            return (
              <div
                key={i}
                style={{
                  display: "flex",
                  alignItems: "center",
                  gap: 24,
                  opacity: k,
                  transform: `translateX(${(1 - k) * -40}px)`,
                  padding: "18px 24px",
                  borderRadius: 24,
                  background: p.chiaro ? (attivo ? "#FFFFFF" : "rgba(255,255,255,0.6)") : attivo ? "rgba(61,220,151,0.12)" : "rgba(255,255,255,0.05)",
                  border: `2px solid ${attivo ? C.verde : p.chiaro ? CHIARO.line : C.line}`,
                  boxShadow: p.chiaro ? "0 8px 24px rgba(0,0,0,0.06)" : "none",
                }}
              >
                {p.numerati ? (
                  <div style={{ minWidth: 56, height: 56, borderRadius: 16, background: C.grad, color: C.ink, fontWeight: 800, fontSize: 30, display: "flex", alignItems: "center", justifyContent: "center" }}>{i + 1}</div>
                ) : (
                  <Spunta ok />
                )}
                <div style={{ fontSize: fs, fontWeight: 700, lineHeight: 1.15, color: ink }}>{v.testo}</div>
              </div>
            );
          })}
        </div>
      </Box>
    </>
  );
};

// ------------------------------------------------------------------ contatore
const Contatore: React.FC<{ p: Extract<Scheda, { tipo: "contatore" }>["props"]; area: Area; dur: number }> = ({ p, area, dur }) => {
  const d = p.durata ?? Math.min(1.4, dur * 0.6);
  const k = useProg(0.1, 0.1 + d, easeIO);
  const k2 = useProg(0.3, 0.7);
  const v0 = p.da ?? 0;
  const v = v0 + (p.a - v0) * k;
  const dec = p.decimali ?? 0;
  const txt = v.toLocaleString("it-IT", { minimumFractionDigits: dec, maximumFractionDigits: dec });
  const full = `${p.prefisso ?? ""}${p.a.toLocaleString("it-IT", { minimumFractionDigits: dec, maximumFractionDigits: dec })}${p.suffisso ?? ""}`;
  const fs = Math.min(280, Math.floor(LARGO / (0.64 * full.length)));
  const barra = p.barra ?? p.suffisso === "%";
  return (
    <>
      <FondoMeta />
      <Box area={area} style={{ alignItems: "center", textAlign: "center" }}>
        <div
          style={{
            fontSize: fs,
            fontWeight: 800,
            lineHeight: 1,
            letterSpacing: -fs * 0.035,
            fontVariantNumeric: "tabular-nums",
            background: C.grad,
            WebkitBackgroundClip: "text",
            backgroundClip: "text",
            color: "transparent",
            paddingBottom: 10,
          }}
        >
          {p.prefisso}
          {txt}
          {p.suffisso}
        </div>
        {barra ? (
          <div style={{ width: LARGO * 0.8, height: 22, borderRadius: 11, background: "rgba(255,255,255,0.08)", marginTop: 26, overflow: "hidden" }}>
            <div style={{ width: `${Math.min(100, (v / (p.suffisso === "%" ? 100 : p.a)) * 100)}%`, height: "100%", background: C.grad, borderRadius: 11 }} />
          </div>
        ) : null}
        {p.etichetta ? (
          <div style={{ opacity: k2, transform: `translateY(${(1 - k2) * 18}px)`, fontSize: 46, fontWeight: 700, lineHeight: 1.2, marginTop: 30, color: C.text, maxWidth: LARGO }}>
            {p.etichetta}
          </div>
        ) : null}
      </Box>
    </>
  );
};

// ------------------------------------------------------------------ chat (stile assistente AI, fondo chiaro)
const Stella: React.FC<{ size: number }> = ({ size }) => (
  <svg width={size} height={size} viewBox="0 0 24 24">
    {Array.from({ length: 8 }).map((_, i) => (
      <rect key={i} x={11} y={1.5} width={2.2} height={9} rx={1.1} fill="#D97757" transform={`rotate(${i * 45} 12 12)`} />
    ))}
  </svg>
);

const Chat: React.FC<{ p: Extract<Scheda, { tipo: "chat" }>["props"]; area: Area; dur: number }> = ({ p, area, dur }) => {
  const t = useT();
  const kU = useProg(0.05, 0.3);
  const r0 = p.risposta_da ?? 0.75;
  const cps = p.cps ?? Math.max(28, p.risposta.length / Math.max(0.8, dur - r0 - 0.6));
  const n = Math.max(0, Math.floor((t - r0 - 0.35) * cps));
  const scritto = p.risposta.slice(0, n);
  const pensa = t >= r0 && t < r0 + 0.35;
  const kA = interpolate(t, [r0, r0 + 0.2], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp" });
  return (
    <>
      <FondoMeta chiaro />
      <Box area={{ top: area.top - 10, bottom: area.bottom }} centro={false} style={{ justifyContent: "flex-end", gap: 26 }}>
        <div style={{ alignSelf: "flex-end", maxWidth: LARGO * 0.82, opacity: kU, transform: `translateY(${(1 - kU) * 30}px)` }}>
          <div style={{ background: "#E9E5DC", color: CHIARO.ink, fontSize: 40, fontWeight: 500, lineHeight: 1.3, padding: "22px 30px", borderRadius: 30, textWrap: "balance" }}>{p.domanda}</div>
        </div>
        <div style={{ opacity: kA, display: "flex", flexDirection: "column", gap: 14, minHeight: 200, justifyContent: "flex-start" }}>
          <div style={{ display: "flex", alignItems: "center", gap: 14 }}>
            <div style={{ transform: `rotate(${pensa ? t * 400 : 0}deg)` }}>
              <Stella size={46} />
            </div>
            <div style={{ fontSize: 30, fontWeight: 700, color: CHIARO.muted }}>{p.nome_ai ?? "Claude"}</div>
          </div>
          <div style={{ fontSize: 40, lineHeight: 1.38, color: CHIARO.ink, fontWeight: 500, whiteSpace: "pre-wrap" }}>
            {scritto}
            {n < p.risposta.length ? <Cursore colore="#D97757" h={38} /> : null}
          </div>
        </div>
        <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", background: "#FFFFFF", border: `2px solid ${CHIARO.line}`, borderRadius: 30, padding: "18px 18px 18px 30px", boxShadow: "0 10px 30px rgba(0,0,0,0.06)" }}>
          <div style={{ fontSize: 30, color: "#A3A29C" }}>Rispondi...</div>
          <div style={{ width: 54, height: 54, borderRadius: 16, background: "#D97757", display: "flex", alignItems: "center", justifyContent: "center" }}>
            <svg width={26} height={26} viewBox="0 0 24 24" fill="none" stroke="#fff" strokeWidth={3} strokeLinecap="round" strokeLinejoin="round">
              <path d="M12 19V5M5 12l7-7 7 7" />
            </svg>
          </div>
        </div>
      </Box>
    </>
  );
};

// ------------------------------------------------------------------ finestra (terminale / codice)
const Finestra: React.FC<{ titolo?: string; area: Area; children: React.ReactNode; tab?: boolean }> = ({ titolo, area, children, tab }) => (
  <>
    <FondoMeta />
    <Box area={area}>
      <div style={{ borderRadius: 28, overflow: "hidden", background: "#0D1320", border: "2px solid rgba(255,255,255,0.10)", boxShadow: "0 30px 80px rgba(0,0,0,0.5)" }}>
        <div style={{ height: 66, display: "flex", alignItems: "center", gap: 12, padding: "0 24px", background: "#151D2E", borderBottom: "2px solid rgba(255,255,255,0.06)" }}>
          {["#FF5F57", "#FEBC2E", "#28C840"].map((c) => (
            <div key={c} style={{ width: 20, height: 20, borderRadius: 10, background: c }} />
          ))}
          {titolo ? (
            <div
              style={{
                marginLeft: 18,
                fontFamily: tab ? MONO : undefined,
                fontSize: 26,
                fontWeight: 600,
                color: C.muted,
                ...(tab ? { background: "#0D1320", padding: "10px 20px", borderRadius: "12px 12px 0 0", marginBottom: -14, borderTop: `3px solid ${C.verde}` } : {}),
              }}
            >
              {titolo}
            </div>
          ) : null}
        </div>
        <div style={{ padding: "28px 30px 34px", fontFamily: MONO }}>{children}</div>
      </div>
    </Box>
  </>
);

const Terminale: React.FC<{ p: Extract<Scheda, { tipo: "terminale" }>["props"]; area: Area; dur: number }> = ({ p, area, dur }) => {
  const t = useT();
  // velocità di battitura: adattata perché tutto finisca 0,4 s prima della fine della scheda
  const car = p.righe.reduce((n, r) => n + (r.cmd?.length ?? 0), 0);
  const fisso = 0.3 + p.righe.reduce((n, r) => n + (r.cmd ? 0.25 : 0) + (r.out ? 0.25 : 0) + (r.pausa ?? 0.2), 0);
  const cps = p.cps ?? Math.max(24, car / Math.max(0.5, dur - fisso - 0.4));
  let cur = 0.3;
  const righe = p.righe.map((r) => {
    const s = cur;
    const fineCmd = s + (r.cmd ? r.cmd.length / cps : 0);
    const outDa = fineCmd + (r.cmd ? 0.25 : 0);
    cur = outDa + (r.out ? 0.25 : 0) + (r.pausa ?? 0.2);
    return { ...r, s, fineCmd, outDa };
  });
  const attiva = righe.findIndex((r) => t < r.fineCmd);
  return (
    <Finestra titolo={p.titolo ?? "Terminale"} area={area}>
      <div style={{ display: "flex", flexDirection: "column", gap: 18, fontSize: 40, lineHeight: 1.35, minHeight: 360 }}>
        {righe.map((r, i) =>
          t < r.s ? null : (
            <div key={i}>
              {r.cmd !== undefined ? (
                <div style={{ color: C.text, wordBreak: "break-all" }}>
                  <span style={{ color: C.verde, fontWeight: 600 }}>❯ </span>
                  {r.cmd.slice(0, Math.floor((t - r.s) * cps))}
                  {i === attiva || (attiva === -1 && i === righe.length - 1 && !r.out) ? <Cursore h={40} /> : null}
                </div>
              ) : null}
              {r.out && t >= r.outDa ? <div style={{ color: C.muted, whiteSpace: "pre-wrap", wordBreak: "break-word", fontSize: 32, marginTop: 6, opacity: interpolate(t, [r.outDa, r.outDa + 0.15], [0, 1], { extrapolateRight: "clamp" }) }}>{r.out}</div> : null}
            </div>
          ),
        )}
        {attiva === -1 && righe.length && righe[righe.length - 1].out ? (
          <div style={{ color: C.text }}>
            <span style={{ color: C.verde, fontWeight: 600 }}>❯ </span>
            <Cursore h={40} />
          </div>
        ) : null}
      </div>
    </Finestra>
  );
};

const KW = /\b(import|from|def|return|class|if|else|elif|for|while|in|await|async|const|let|var|function|new|public|private|static|using|namespace|var|true|false|True|False|None|null)\b/;
const colora = (riga: string): React.ReactNode[] => {
  const out: React.ReactNode[] = [];
  const re = /(#.*$|\/\/.*$)|("[^"]*"?|'[^']*'?)|(\b\d+(?:\.\d+)?\b)|(\b[A-Za-z_]\w*\b)|(\s+|.)/g;
  let m: RegExpExecArray | null;
  let k = 0;
  while ((m = re.exec(riga))) {
    const [tok, com, str, num, id] = m;
    let col: string = C.text;
    if (com) col = "#6A7A93";
    else if (str) col = "#F2C76E";
    else if (num) col = "#F78C6C";
    else if (id && KW.test(id)) col = "#C792EA";
    else if (id && riga[m.index + tok.length] === "(") col = C.blu;
    out.push(
      <span key={k++} style={{ color: col }}>
        {tok}
      </span>,
    );
  }
  return out;
};

const Codice: React.FC<{ p: Extract<Scheda, { tipo: "codice" }>["props"]; area: Area; dur: number }> = ({ p, area, dur }) => {
  const t = useT();
  const righe = p.codice.replace(/\n$/, "").split("\n");
  const tot = p.codice.length;
  const cps = p.cps ?? Math.max(30, tot / Math.max(0.8, dur * 0.6));
  const n = p.scrivi === false ? tot : Math.floor((t - 0.25) * cps);
  const fs = Math.max(30, Math.min(38, Math.floor((LARGO - 140) / (0.6 * Math.max(...righe.map((r) => r.length), 20)))));
  let rest = n;
  const evid = new Set(p.evidenzia ?? []);
  const fineScrittura = 0.25 + tot / cps;
  const kE = interpolate(t, [fineScrittura, fineScrittura + 0.25], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp" });
  return (
    <Finestra titolo={p.file ?? "main.py"} area={area} tab>
      <div style={{ fontSize: fs, lineHeight: 1.55 }}>
        {righe.map((r, i) => {
          const vis = r.slice(0, Math.max(0, rest));
          const qui = rest >= 0 && rest <= r.length;
          rest -= r.length + 1;
          if (vis.length === 0 && !qui && rest < 0) return <div key={i} style={{ height: fs * 1.55 }} />;
          return (
            <div key={i} style={{ display: "flex", whiteSpace: "pre-wrap", wordBreak: "break-word", background: evid.has(i + 1) ? `rgba(61,220,151,${0.16 * kE})` : "transparent", borderLeft: `5px solid ${evid.has(i + 1) ? `rgba(61,220,151,${kE})` : "transparent"}`, margin: "0 -30px", padding: "0 25px" }}>
              <span style={{ width: fs * 1.6, color: "#3F4D66", flexShrink: 0 }}>{i + 1}</span>
              <span>
                {colora(vis)}
                {qui && n < tot ? <Cursore h={fs * 1.1} /> : null}
              </span>
            </div>
          );
        })}
      </div>
    </Finestra>
  );
};

// ------------------------------------------------------------------ confronto prima/dopo
const Confronto: React.FC<{ p: Extract<Scheda, { tipo: "confronto" }>["props"]; area: Area; dur: number }> = ({ p, area, dur }) => {
  const t = useT();
  const d0 = p.dopo_da ?? Math.min(1.6, dur * 0.45);
  const kP = useProg(0.05, 0.3);
  const kD = useProg(d0, d0 + 0.25);
  const lato = (ok: boolean, x: { titolo?: string; punti: string[] }, k: number, t0: number) => (
    <div
      style={{
        opacity: k,
        transform: `translateY(${(1 - k) * 40}px) scale(${0.96 + 0.04 * k})`,
        borderRadius: 28,
        padding: "26px 30px",
        background: ok ? "linear-gradient(135deg,rgba(61,220,151,0.16),rgba(45,156,219,0.12))" : "rgba(255,107,107,0.08)",
        border: `2px solid ${ok ? C.verde : "rgba(255,107,107,0.45)"}`,
        filter: !ok && t > d0 + 0.2 ? "saturate(0.6)" : undefined,
      }}
    >
      <div style={{ fontSize: 30, fontWeight: 800, letterSpacing: 5, textTransform: "uppercase", color: ok ? C.verde : C.rosso, marginBottom: 16 }}>{x.titolo ?? (ok ? "Dopo" : "Prima")}</div>
      <div style={{ display: "flex", flexDirection: "column", gap: 14 }}>
        {x.punti.map((s, i) => {
          const ki = interpolate(t, [t0 + 0.12 + i * 0.18, t0 + 0.32 + i * 0.18], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp" });
          return (
            <div key={i} style={{ display: "flex", alignItems: "center", gap: 18, opacity: ki }}>
              <Spunta ok={ok} size={46} />
              <div style={{ fontSize: 40, fontWeight: 700, color: ok ? C.text : "#E6D3D3", lineHeight: 1.15, textDecoration: !ok && t > d0 + 0.3 ? "line-through" : "none", textDecorationColor: "rgba(255,107,107,0.7)", textDecorationThickness: 4 }}>
                {s}
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
  return (
    <>
      <FondoMeta />
      <Box area={area} style={{ gap: 22 }}>
        {p.titolo ? <div style={{ fontSize: 54, fontWeight: 800, color: C.text, letterSpacing: -1, marginBottom: 4 }}>{p.titolo}</div> : null}
        {lato(false, p.prima, kP, 0.05)}
        {lato(true, p.dopo, kD, d0)}
      </Box>
    </>
  );
};

// ------------------------------------------------------------------ immagine (zoom lento)
const Didascalia: React.FC<{ testo?: string; bottom: number }> = ({ testo, bottom }) =>
  testo ? (
    <div style={{ position: "absolute", left: SAFE.l, width: LARGO, top: bottom - 84, display: "flex", justifyContent: "center" }}>
      <div style={{ background: "rgba(10,16,28,0.88)", color: C.text, fontSize: 34, fontWeight: 700, padding: "14px 28px", borderRadius: 18, border: `2px solid ${C.line}` }}>{testo}</div>
    </div>
  ) : null;

const Immagine: React.FC<{ p: Extract<Scheda, { tipo: "immagine" }>["props"]; area: Area; dur: number }> = ({ p, area, dur }) => {
  const [z0, z1] = p.zoom ?? [1.0, 1.08];
  const k = useProg(0, dur, (x) => x);
  const cornice = p.cornice ?? true;
  const top = cornice ? area.top : 0;
  const h = cornice ? area.bottom - area.top - (p.didascalia ? 100 : 0) : 960;
  return (
    <>
      <FondoMeta />
      <div style={{ position: "absolute", left: cornice ? 40 : 0, width: cornice ? VW - 80 : VW, top, height: h, borderRadius: cornice ? 30 : 0, overflow: "hidden", boxShadow: cornice ? "0 30px 80px rgba(0,0,0,0.5)" : undefined, background: "#fff" }}>
        <Img src={src(p.file)} style={{ width: "100%", height: "100%", objectFit: p.adatta ?? "cover", transform: `scale(${z0 + (z1 - z0) * k})` }} />
      </div>
      <Didascalia testo={p.didascalia} bottom={area.bottom + (cornice ? 0 : 0)} />
    </>
  );
};

// ------------------------------------------------------------------ clip schermo con crop e zoom/pan
const Clip: React.FC<{ p: Extract<Scheda, { tipo: "clip" }>["props"]; area: Area; dur: number }> = ({ p, area, dur }) => {
  const { fps } = useVideoConfig();
  const W = p.w ?? 1920, H = p.h ?? 1080;
  const [cx, cy, cw, ch] = p.crop ?? [0, 0, W, H];
  const cornice = p.cornice ?? true;
  const bx = cornice ? 40 : 0, bw = cornice ? VW - 80 : VW;
  const by = cornice ? area.top : 0, bh = cornice ? area.bottom - area.top - (p.didascalia ? 100 : 0) : 960;
  const v0: Vista = p.da_vista ?? { x: 0.5, y: 0.5, scala: 1 };
  const v1: Vista = p.a_vista ?? v0;
  const [a0, a1] = p.anim ?? [0.3, 0.7];
  const k = useProg(a0, Math.min(dur, a1), easeIO);
  const x = v0.x + (v1.x - v0.x) * k, y = v0.y + (v1.y - v0.y) * k, sc = v0.scala + (v1.scala - v0.scala) * k;
  const base = Math.max(bw / cw, bh / ch);
  const s = base * sc;
  // punto focale (x,y) del crop al centro del riquadro, senza mostrare bordi vuoti
  let left = bw / 2 - (cx + x * cw) * s;
  let top = bh / 2 - (cy + y * ch) * s;
  left = Math.min(-cx * s, Math.max(bw - (cx + cw) * s, left));
  top = Math.min(-cy * s, Math.max(bh - (cy + ch) * s, top));
  return (
    <>
      <FondoMeta />
      <div style={{ position: "absolute", left: bx, top: by, width: bw, height: bh, overflow: "hidden", borderRadius: cornice ? 30 : 0, boxShadow: cornice ? "0 30px 80px rgba(0,0,0,0.5)" : undefined, border: cornice ? "2px solid rgba(255,255,255,0.12)" : undefined, background: "#000" }}>
        <OffthreadVideo
          src={src(p.file)}
          muted
          trimBefore={Math.round((p.t_file ?? 0) * fps)}
          style={{ position: "absolute", left, top, width: W * s, height: H * s, maxWidth: "none" }}
        />
      </div>
      <Didascalia testo={p.didascalia} bottom={area.bottom} />
    </>
  );
};

// ------------------------------------------------------------------ router
export const SchedaView: React.FC<{ s: Scheda; area: Area }> = ({ s, area }) => {
  const dur = s.a - s.da;
  switch (s.tipo) {
    case "parola":
      return <Parola p={s.props} area={area} />;
    case "punti":
      return <Punti p={s.props} area={area} dur={dur} />;
    case "contatore":
      return <Contatore p={s.props} area={area} dur={dur} />;
    case "chat":
      return <Chat p={s.props} area={area} dur={dur} />;
    case "terminale":
      return <Terminale p={s.props} area={area} dur={dur} />;
    case "codice":
      return <Codice p={s.props} area={area} dur={dur} />;
    case "confronto":
      return <Confronto p={s.props} area={area} dur={dur} />;
    case "immagine":
      return <Immagine p={s.props} area={area} dur={dur} />;
    case "clip":
      return <Clip p={s.props} area={area} dur={dur} />;
    case "messaggi":
      return <Messaggi p={s.props} area={area} />;
    case "numerate":
      return <Numerate p={s.props} area={area} />;
    case "barre":
      return <Barre p={s.props} area={area} />;
    case "foglio":
      return <Foglio p={s.props} area={area} />;
    case "recensione":
      return <Recensione p={s.props} area={area} />;
    case "icone":
      return <Icone p={s.props} area={area} />;
    case "contesto":
      return <Contesto p={s.props} area={area} />;
    default:
      return null;
  }
};
