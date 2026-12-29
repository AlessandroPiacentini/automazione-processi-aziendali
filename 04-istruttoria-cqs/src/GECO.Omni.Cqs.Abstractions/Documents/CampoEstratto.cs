namespace GECO.Omni.Cqs;

/// <summary>
/// Un singolo campo estratto da un documento, con provenienza obbligatoria: ogni campo sa da quale
/// documento viene, così ogni numero mostrato nel demo è cliccabile fino alla sua fonte (§4, §11.1
/// del documento sorgente).
/// </summary>
/// <param name="Nome">Nome logico del campo (es. <c>"NettoMensile"</c>, <c>"TfrMaturato"</c>).</param>
/// <param name="Valore">Valore estratto come stringa (formattazione/parsing a carico del consumer). Null se il campo non è stato trovato.</param>
/// <param name="Confidence">Confidenza dell'estrazione, in [0,1]. Sotto la soglia configurata il campo va marcato «da verificare» (gating HIL, FASE 3.4).</param>
/// <param name="DocumentoFonteId">Identificativo del <see cref="DocumentoPratica"/> da cui il campo è stato estratto. Sempre presente.</param>
/// <param name="Nota">Nota libera opzionale (es. ambiguità riscontrata durante l'estrazione).</param>
public sealed record CampoEstratto(
    string Nome,
    string? Valore,
    double Confidence,
    string DocumentoFonteId,
    string? Nota = null);
