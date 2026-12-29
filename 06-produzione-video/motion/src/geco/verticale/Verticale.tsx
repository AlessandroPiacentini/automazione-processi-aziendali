import React from "react";
import { AbsoluteFill, CalculateMetadataFunction, OffthreadVideo, Sequence, interpolate, useCurrentFrame, useVideoConfig } from "remotion";
import { caricaFonti, FONT, C } from "../tema";
import { CtaPannello } from "./Cta";
import { FondoMeta, META, SAFE, VH, VW, ease, easeIO, src, useT } from "./comuni";
import { Area, SchedaView } from "./schede";
import { CapitoloPill, Sottotitoli, TitoloHook } from "./testi";
import type { Punch, Scheda, VerticaleProps } from "./tipi";

export const FPS_V = 30;
const USCITA = 6; // fotogrammi di uscita (200 ms) sovrapposti alla scheda successiva
const ENTRATA = 6; // 200 ms

export const durataVerticale: CalculateMetadataFunction<VerticaleProps> = async ({ props }) => ({
  durationInFrames: Math.max(30, Math.round((props.durata_s || 10) * FPS_V)),
});

/** Fattore di punch-in al tempo t: rampe di 200 ms in entrata/uscita. */
const scalaPunch = (punch: Punch[], t: number) => {
  let s = 1;
  for (const p of punch) {
    const sc = p.scala ?? 1.1;
    const kin = interpolate(t, [p.da, p.da + 0.2], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp", easing: easeIO });
    const kout = interpolate(t, [p.a - 0.2, p.a], [1, 0], { extrapolateLeft: "clamp", extrapolateRight: "clamp", easing: easeIO });
    s = Math.max(s, 1 + (sc - 1) * Math.min(kin, kout));
  }
  return s;
};

/** Contenitore di una scheda: entrata rapida (slide/scale 200 ms) e uscita sovrapposta alla successiva. */
const Transizione: React.FC<{ i: number; durF: number; children: React.ReactNode }> = ({ i, durF, children }) => {
  const f = useCurrentFrame();
  const kin = interpolate(f, [0, ENTRATA], [0, 1], { extrapolateRight: "clamp", easing: ease });
  const kout = interpolate(f, [durF, durF + USCITA], [0, 1], { extrapolateLeft: "clamp", extrapolateRight: "clamp", easing: ease });
  const tipo = i % 3;
  const tx = tipo === 1 ? (1 - kin) * VW * 0.6 : 0;
  const ty = tipo === 0 ? (1 - kin) * 140 : 0;
  const sc = (tipo === 2 ? 0.86 + 0.14 * kin : 0.97 + 0.03 * kin) * (1 - 0.05 * kout);
  return (
    <AbsoluteFill style={{ opacity: Math.min(tipo === 2 ? kin : 1, 1 - kout), transform: `translate(${tx}px, ${ty}px) scale(${sc})`, overflow: "hidden" }}>
      {children}
    </AbsoluteFill>
  );
};

/** La metà alta (tela 1080x960) con le schede in sequenza. */
const MetaAlta: React.FC<{ sopra: Scheda[]; area: Area }> = ({ sopra, area }) => {
  const { fps } = useVideoConfig();
  return (
    <AbsoluteFill style={{ width: VW, height: META, overflow: "hidden" }}>
      <FondoMeta />
      {sopra.map((s, i) => {
        const from = Math.round(s.da * fps);
        const durF = Math.max(1, Math.round(s.a * fps) - from);
        return (
          <Sequence key={i} from={from} durationInFrames={durF + USCITA} layout="none">
            <Transizione i={i} durF={durF}>
              <SchedaView s={s} area={area} />
            </Transizione>
          </Sequence>
        );
      })}
    </AbsoluteFill>
  );
};

export const Verticale: React.FC<VerticaleProps> = (p) => {
  caricaFonti();
  const t = useT();
  const split = p.layout !== "pieno";
  const punch = scalaPunch(p.punch ?? [], t);
  const cropY = p.crop_y ?? 300;
  const sopra = [...(p.sopra ?? [])].sort((a, b) => a.da - b.da);
  const area: Area = { top: p.contatore_capitolo ? 230 : 150, bottom: 870 };
  const ctaAttiva = p.cta && t >= p.cta.da;
  const titoloAttivo = p.titolo && t < p.titolo.a_s;
  const schedaAttiva = sopra.some((s) => t >= s.da && t < s.a);

  const camera = (
    <OffthreadVideo src={src(p.camera)} muted={p.muto} style={{ width: VW, height: VH, objectFit: "cover", display: "block" }} />
  );

  return (
    <AbsoluteFill style={{ background: "#000", fontFamily: FONT, color: C.text }}>
      {split ? (
        <>
          {/* metà sotto: camera ritagliata 1080x960, volto nel terzo alto */}
          <div style={{ position: "absolute", left: 0, top: META, width: VW, height: META, overflow: "hidden" }}>
            <div style={{ position: "absolute", left: 0, top: -cropY, width: VW, height: VH, transform: `scale(${punch})`, transformOrigin: `${VW / 2}px ${cropY + META * 0.33}px` }}>{camera}</div>
          </div>
          {/* metà sopra */}
          <div style={{ position: "absolute", left: 0, top: 0, width: VW, height: META, overflow: "hidden" }}>
            <AbsoluteFill style={{ filter: titoloAttivo && schedaAttiva ? "blur(14px) brightness(0.55)" : undefined }}>
              <MetaAlta sopra={sopra} area={area} />
            </AbsoluteFill>
            {p.cta ? <CtaPannello cta={p.cta} top={0} h={META} /> : null}
          </div>
        </>
      ) : (
        <>
          <div style={{ position: "absolute", inset: 0, overflow: "hidden" }}>
            <div style={{ position: "absolute", inset: 0, transform: `scale(${punch})`, transformOrigin: `${VW / 2}px ${p.volto_y ?? 620}px` }}>{camera}</div>
          </div>
          {/* pieno: le schede compaiono come pannello flottante in alto */}
          {sopra.length ? (
            <AbsoluteFill style={{ opacity: titoloAttivo ? 0 : 1 }}>
              <SchedePieno sopra={sopra} area={area} />
            </AbsoluteFill>
          ) : null}
          {p.cta ? (
            <div style={{ position: "absolute", left: 0, right: 0, top: 640, height: 880 }}>
              {ctaAttiva ? <AbsoluteFill style={{ background: "linear-gradient(180deg,rgba(0,0,0,0),rgba(0,0,0,0.55) 20%,rgba(0,0,0,0.55) 80%,rgba(0,0,0,0))" }} /> : null}
              <CtaPannello cta={p.cta} top={0} h={880} sfondo={false} />
            </div>
          ) : null}
        </>
      )}
      {p.titolo ? <TitoloHook t={p.titolo} centroY={split ? META / 2 : 420} /> : null}
      {p.contatore_capitolo && !ctaAttiva ? <CapitoloPill c={p.contatore_capitolo} /> : null}
      {p.parole?.length && !(ctaAttiva && !split) ? (
        <Sottotitoli
          parole={p.parole}
          evidenzia={p.evidenzia}
          colore={p.colore_evidenzia}
          stile={p.stile_sottotitoli}
          centroY={split ? META : Math.round(SAFE.bottom - 200)}
        />
      ) : null}
    </AbsoluteFill>
  );
};

/** Layout pieno: la metà alta in un pannello arrotondato (scala 0,84) visibile solo durante le schede. */
const SchedePieno: React.FC<{ sopra: Scheda[]; area: Area }> = ({ sopra, area }) => {
  const { fps } = useVideoConfig();
  const S = 0.84;
  return (
    <>
      {sopra.map((s, i) => {
        const from = Math.round(s.da * fps);
        const durF = Math.max(1, Math.round(s.a * fps) - from);
        return (
          <Sequence key={i} from={from} durationInFrames={durF + USCITA} layout="none">
            <div style={{ position: "absolute", left: (VW - VW * S) / 2 - 20, top: 190, width: VW * S, height: META * S, borderRadius: 36, overflow: "hidden", boxShadow: "0 30px 90px rgba(0,0,0,0.55)" }}>
              <div style={{ width: VW, height: META, transform: `scale(${S})`, transformOrigin: "0 0", position: "relative" }}>
                <Transizione i={i} durF={durF}>
                  <SchedaView s={s} area={{ top: 110, bottom: area.bottom }} />
                </Transizione>
              </div>
            </div>
          </Sequence>
        );
      })}
    </>
  );
};

export const verticaleDefault: VerticaleProps = {
  durata_s: 20,
  camera: "v2/prova/camera_montata.mp4",
  layout: "split",
  crop_y: 300,
  titolo: { testo: "Il prompt che uso ogni giorno", evidenzia: ["prompt"], a_s: 2.5 },
  parole: [],
  sopra: [],
};
