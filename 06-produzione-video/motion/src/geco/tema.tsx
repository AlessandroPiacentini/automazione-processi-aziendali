import React from "react";
import {
  AbsoluteFill,
  continueRender,
  delayRender,
  interpolate,
  spring,
  staticFile,
  useCurrentFrame,
  useVideoConfig,
} from "remotion";

export const C = {
  ink: "#0A101C",
  ink2: "#111A2B",
  card: "rgba(255,255,255,0.045)",
  line: "rgba(255,255,255,0.10)",
  text: "#F0F4FA",
  muted: "#AEB9CB",
  verde: "#3DDC97",
  blu: "#2D9CDB",
  rosso: "#FF6B6B",
  grad: "linear-gradient(90deg,#3DDC97,#2D9CDB)",
};

export const FONT = "Inter, sans-serif";
export const MONO = "'JetBrains Mono', monospace";

// Area libera per il riquadro della camera (stessi valori del motore: 544x306, margine 48)
export const PIP = { w: 544, h: 306, m: 48 };

const fonti: [string, string, string][] = [
  ["Inter", "Inter-Regular.otf", "400"],
  ["Inter", "Inter-Medium.otf", "500"],
  ["Inter", "Inter-SemiBold.otf", "600"],
  ["Inter", "Inter-Bold.otf", "700"],
  ["Inter", "Inter-ExtraBold.otf", "800"],
  ["JetBrains Mono", "jetbrains-mono-latin-400-normal.woff2", "400"],
  ["JetBrains Mono", "jetbrains-mono-latin-600-normal.woff2", "600"],
];

let caricati = false;
export const caricaFonti = () => {
  if (caricati || typeof document === "undefined") return;
  caricati = true;
  const h = delayRender("font");
  Promise.all(
    fonti.map(([f, file, w]) => {
      const ff = new FontFace(f, `url(${staticFile("fonts/" + file)})`, { weight: w });
      return ff.load().then((x) => document.fonts.add(x));
    }),
  )
    .then(() => continueRender(h))
    .catch(() => continueRender(h));
};

/** 0→1 con molla a partire dal secondo `t`. */
export const useAppare = (t = 0, durata = 18) => {
  const f = useCurrentFrame();
  const { fps } = useVideoConfig();
  return spring({ frame: f - Math.round(t * fps), fps, durationInFrames: durata, config: { damping: 200 } });
};

export const Entra: React.FC<{ t?: number; dy?: number; dx?: number; children: React.ReactNode; style?: React.CSSProperties }> = ({
  t = 0,
  dy = 26,
  dx = 0,
  children,
  style,
}) => {
  const p = useAppare(t);
  return (
    <div style={{ opacity: p, transform: `translate(${(1 - p) * dx}px, ${(1 - p) * dy}px)`, ...style }}>
      {children}
    </div>
  );
};

export const Sfondo: React.FC<{ children?: React.ReactNode }> = ({ children }) => {
  caricaFonti();
  const f = useCurrentFrame();
  const drift = interpolate(f, [0, 1800], [0, 90]);
  return (
    <AbsoluteFill style={{ background: C.ink, fontFamily: FONT, color: C.text, overflow: "hidden" }}>
      <div
        style={{
          position: "absolute",
          inset: 0,
          backgroundImage:
            "linear-gradient(rgba(255,255,255,0.035) 1px, transparent 1px), linear-gradient(90deg, rgba(255,255,255,0.035) 1px, transparent 1px)",
          backgroundSize: "60px 60px",
          maskImage: "radial-gradient(ellipse 80% 70% at 35% 40%, black 30%, transparent 85%)",
          WebkitMaskImage: "radial-gradient(ellipse 80% 70% at 35% 40%, black 30%, transparent 85%)",
        }}
      />
      <div
        style={{
          position: "absolute",
          width: 1600,
          height: 1200,
          right: -560 + drift,
          top: -640,
          background: "radial-gradient(closest-side, rgba(45,156,219,0.20), transparent)",
        }}
      />
      <div
        style={{
          position: "absolute",
          width: 1400,
          height: 1000,
          left: -520 + drift * 0.6,
          bottom: -620,
          background: "radial-gradient(closest-side, rgba(61,220,151,0.10), transparent)",
        }}
      />
      <div style={{ position: "absolute", inset: 0, background: "radial-gradient(ellipse at center, transparent 55%, rgba(0,0,0,0.35))" }} />
      {children}
    </AbsoluteFill>
  );
};

export const Trasparente: React.FC<{ children?: React.ReactNode }> = ({ children }) => {
  caricaFonti();
  return <AbsoluteFill style={{ fontFamily: FONT, color: C.text }}>{children}</AbsoluteFill>;
};

/** Cornice decorativa dove il motore metterà la camera (solo nei layout full_pip). */
export const CorniceCamera: React.FC<{ attiva?: boolean }> = ({ attiva }) => {
  const p = useAppare(0.1);
  if (!attiva) return null;
  return (
    <div
      style={{
        position: "absolute",
        right: PIP.m - 4,
        bottom: PIP.m - 4,
        width: PIP.w + 8,
        height: PIP.h + 8,
        borderRadius: 26,
        background: C.grad,
        opacity: p,
        boxShadow: "0 20px 60px rgba(0,0,0,0.45)",
      }}
    />
  );
};

export const Titolo: React.FC<{ kicker?: string; testo: string; t?: number; largo?: number }> = ({
  kicker,
  testo,
  t = 0,
  largo = 1300,
}) => {
  const p = useAppare(t + 0.15, 24);
  return (
    <div style={{ position: "absolute", left: M.x, top: 84, width: Math.max(largo, 1400) }}>
      {kicker ? (
        <Entra t={t} dy={12}>
          <div
            style={{
              display: "inline-flex",
              alignItems: "center",
              gap: 12,
              padding: "8px 18px 8px 14px",
              borderRadius: 999,
              background: "rgba(61,220,151,0.10)",
              border: "1.5px solid rgba(61,220,151,0.35)",
              fontSize: 24,
              fontWeight: 700,
              letterSpacing: 3,
              textTransform: "uppercase",
              color: C.verde,
            }}
          >
            <div style={{ width: 10, height: 10, borderRadius: 5, background: C.grad }} />
            {kicker}
          </div>
        </Entra>
      ) : null}
      <Entra t={t + 0.05} dy={18}>
        <div style={{ fontSize: 72, fontWeight: 800, lineHeight: 1.06, marginTop: 18, letterSpacing: -1.2 }}>{testo}</div>
      </Entra>
      <div style={{ height: 5, width: 180 * p, background: C.grad, borderRadius: 3, marginTop: 22 }} />
    </div>
  );
};

/** Geometria comune: margini, area del titolo, rettangolo della camera. */
export const M = { x: 120, destra: 1920 - 120, top: 300 };
export const RETT_PIP = { x: 1920 - PIP.m - PIP.w, y: 1080 - PIP.m - PIP.h };
/** Fascia alta a tutta larghezza (sopra la camera) e colonna sinistra (accanto alla camera). */
export const AREA = (pip?: boolean) => ({
  pieno: { x: M.x, w: M.destra - M.x, yMax: pip ? RETT_PIP.y - 36 : 1080 - 90 },
  sinistra: { x: M.x, w: (pip ? RETT_PIP.x - 70 : M.destra) - M.x, yMax: 1080 - 70 },
});

export const vetro: React.CSSProperties = {
  background: "linear-gradient(160deg, rgba(255,255,255,0.075), rgba(255,255,255,0.025))",
  border: "1.5px solid rgba(255,255,255,0.11)",
  boxShadow: "0 18px 50px rgba(0,0,0,0.35), inset 0 1px 0 rgba(255,255,255,0.06)",
};

/** Dimensione del testo che entra in una larghezza (stima per Inter bold). */
export const adatta = (testo: string, larg: number, max: number, min = 22, righe = 2) => {
  const parole = testo.split(/\s+/);
  const lunga = Math.max(...parole.map((w) => w.length), 1);
  const perLunga = larg / (lunga * 0.6);
  const perTotale = (larg * righe) / (testo.length * 0.56);
  return Math.max(min, Math.min(max, perLunga, perTotale));
};

/** Larghezza utile del contenuto: lascia libera la colonna della camera se pip=true. */
export const larghezza = (pip?: boolean) => (pip ? 1920 - 120 - PIP.w - PIP.m - 80 : 1920 - 240);

export type BaseProps = { durata_s: number; pip?: boolean; kicker?: string };
