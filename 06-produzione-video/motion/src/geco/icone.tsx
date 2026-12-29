import React from "react";

// Icone a tratto (24x24), disegnate per il corso. Nome esplicito con `icona`, altrimenti dedotto dal testo.
const P: Record<string, React.ReactNode> = {
  mail: (
    <>
      <rect x="3" y="5" width="18" height="14" rx="2.5" />
      <path d="M3.5 7l8.5 6 8.5-6" />
    </>
  ),
  file: (
    <>
      <path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z" />
      <path d="M14 3v5h5M9 13h6M9 17h4" />
    </>
  ),
  modello: (
    <>
      <rect x="6" y="6" width="12" height="12" rx="2.5" />
      <path d="M9.5 10h5v4h-5zM9 2.5V6M15 2.5V6M9 18v3.5M15 18v3.5M2.5 9H6M2.5 15H6M18 9h3.5M18 15h3.5" />
    </>
  ),
  codice: <path d="M8.5 7L3.5 12l5 5M15.5 7l5 5-5 5M13.5 4.5l-3 15" />,
  database: (
    <>
      <ellipse cx="12" cy="5.5" rx="7.5" ry="2.8" />
      <path d="M4.5 5.5v13c0 1.6 3.4 2.8 7.5 2.8s7.5-1.2 7.5-2.8v-13M4.5 12c0 1.6 3.4 2.8 7.5 2.8s7.5-1.2 7.5-2.8" />
    </>
  ),
  calendario: (
    <>
      <rect x="3.5" y="5" width="17" height="15.5" rx="2.5" />
      <path d="M3.5 10h17M8 3v4M16 3v4M8 14h2M14 14h2M8 17.5h2" />
    </>
  ),
  chat: <path d="M20.5 12a8 8 0 0 1-11.6 7.1L3.5 20.5l1.4-4.9A8 8 0 1 1 20.5 12z" />,
  risposta: (
    <>
      <path d="M20.5 12a8 8 0 0 1-11.6 7.1L3.5 20.5l1.4-4.9A8 8 0 1 1 20.5 12z" />
      <path d="M8.5 12.2l2.4 2.3 4.6-4.8" />
    </>
  ),
  ingranaggio: (
    <>
      <circle cx="12" cy="12" r="3.2" />
      <path d="M12 2.8v2.6M12 18.6v2.6M21.2 12h-2.6M5.4 12H2.8M18.5 5.5l-1.8 1.8M7.3 16.7l-1.8 1.8M18.5 18.5l-1.8-1.8M7.3 7.3L5.5 5.5" />
      <circle cx="12" cy="12" r="6.6" />
    </>
  ),
  rete: (
    <>
      <circle cx="12" cy="5" r="2.5" />
      <circle cx="5" cy="18.5" r="2.5" />
      <circle cx="12" cy="18.5" r="2.5" />
      <circle cx="19" cy="18.5" r="2.5" />
      <path d="M12 7.5v8.5M10.6 7l-4.4 9.3M13.4 7l4.4 9.3" />
    </>
  ),
  bivio: <path d="M12 21v-7.5M12 13.5L5.5 7M12 13.5L18.5 7M5.5 7V3.5M5.5 7H9M18.5 7V3.5M18.5 7H15" />,
  scudo: (
    <>
      <path d="M12 3l7.5 3v5.5c0 4.6-3.2 8.3-7.5 9.5-4.3-1.2-7.5-4.9-7.5-9.5V6z" />
      <path d="M8.8 12.2l2.3 2.3 4.2-4.4" />
    </>
  ),
  bandiera: <path d="M5 21V4M5 4h11.5l-2.2 4 2.2 4H5" />,
  cerca: (
    <>
      <circle cx="10.5" cy="10.5" r="6.5" />
      <path d="M15.5 15.5l5 5" />
    </>
  ),
  utente: (
    <>
      <circle cx="12" cy="8" r="4" />
      <path d="M4 21c.8-4 4-6.5 8-6.5s7.2 2.5 8 6.5" />
    </>
  ),
  ciclo: <path d="M20 12a8 8 0 0 1-14.3 4.9M4 12a8 8 0 0 1 14.3-4.9M18.5 3v4.3h-4.3M5.5 21v-4.3h4.3" />,
  testo: <path d="M5 6.5h14M5 11h14M5 15.5h9M5 20h6" />,
  scintilla: <path d="M12 3l2 6.2L20.5 12 14 14.3 12 21l-2-6.7L3.5 12 10 9.2z" />,
  magazzino: (
    <>
      <path d="M3 9l9-5 9 5v11.5H3z" />
      <path d="M7.5 20.5v-7h9v7M7.5 16.5h9" />
    </>
  ),
  camion: (
    <>
      <path d="M2.5 6h11v10h-11zM13.5 9.5h4.2l3 3.4V16h-7.2" />
      <circle cx="6.5" cy="17.5" r="2" />
      <circle cx="17" cy="17.5" r="2" />
    </>
  ),
  strumento: <path d="M14.7 6.3a4 4 0 0 0 5 5L12 19a2.8 2.8 0 0 1-4-4l7.7-7.7zM14.7 6.3l2.4-2.4M3.5 20.5l3-3" />,
  check: <path d="M5 12.5l4.5 4.5L19.5 7" />,
  avviso: (
    <>
      <path d="M12 3.5l9.5 16.5h-19z" />
      <path d="M12 10v4.5M12 17.4v.2" />
    </>
  ),
  occhio: (
    <>
      <path d="M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12z" />
      <circle cx="12" cy="12" r="3" />
    </>
  ),
  libro: <path d="M4 5.5A2.5 2.5 0 0 1 6.5 3H20v15.5H6.5A2.5 2.5 0 0 0 4 21zM4 21a2.5 2.5 0 0 1 2.5-2.5H20V21z" />,
  lucchetto: (
    <>
      <rect x="4.5" y="10.5" width="15" height="10.5" rx="2.5" />
      <path d="M8 10.5V7.5a4 4 0 0 1 8 0v3" />
    </>
  ),
};

// parole chiave → icona (minuscolo, si cerca come sottostringa)
const REGOLE: [RegExp, string][] = [
  [/mail|posta/, "mail"],
  [/allegat|file|pdf|word|excel|documen/, "file"],
  [/gestional|database|\bdb\b|sqlite|tabell/, "database"],
  [/calendar|prenot|appuntament|agenda/, "calendario"],
  [/orchestr/, "rete"],
  [/worker|esegu/, "ingranaggio"],
  [/router|classific|smista|instrad/, "bivio"],
  [/verific|valid|controll|sicur/, "scudo"],
  [/modello|\bai\b|llm|claude|agente/, "modello"],
  [/codice|python|funzion|script|json|deserializ/, "codice"],
  [/tool|strument/, "strumento"],
  [/messagg|richiesta|chat|domanda/, "chat"],
  [/rispost/, "risposta"],
  [/output|risultat|finale|consegn/, "bandiera"],
  [/magazzin|produzion/, "magazzino"],
  [/spedizion|trasport/, "camion"],
  [/estra|lettura|legge|ocr|testo/, "testo"],
  [/ciclo|ripet|riparte/, "ciclo"],
  [/cliente|utente|persona|umano|titolare/, "utente"],
  [/informazion|cerca|ricerca/, "cerca"],
  [/prompt/, "scintilla"],
];

export const iconaPer = (testo: string, esplicita?: string): string | undefined => {
  if (esplicita) return P[esplicita] ? esplicita : undefined;
  const t = testo.toLowerCase();
  for (const [r, n] of REGOLE) if (r.test(t)) return n;
  return undefined;
};

export const Icona: React.FC<{ nome?: string; size?: number; colore?: string; spessore?: number }> = ({
  nome,
  size = 44,
  colore = "currentColor",
  spessore = 1.8,
}) => {
  if (!nome || !P[nome]) return null;
  return (
    <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke={colore} strokeWidth={spessore} strokeLinecap="round" strokeLinejoin="round">
      {P[nome]}
    </svg>
  );
};
