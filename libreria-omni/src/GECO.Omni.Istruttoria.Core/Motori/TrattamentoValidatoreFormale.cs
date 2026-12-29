namespace GECO.Omni.Istruttoria.Core.Motori;

/// <summary>
/// Punto Policy Cliente, `validatori[].gravita` —
/// punto unico condiviso da <see cref="SchemaGuidedDefinizioneExtractor"/>/<see cref="VisionDefinizioneExtractor"/>
/// (prima duplicato identico in entrambi — stessa classe di rischio già trovata e corretta per
/// l'instradamento gravità→canale in <c>LiveTranslatorGenerico</c>, App.IstruttoriaDemoWeb).
///
/// <para>
/// Decide confidence+nota+stato per un campo che ha fallito <see cref="ValidatoriFormali.Valida"/>, secondo
/// <see cref="GECO.Omni.Istruttoria.InstradamentoEsito"/> (Istruttoria.Abstractions — la stessa funzione
/// che decide anche il canale di confronti/giudice). Il PREFISSO della nota resta testo per l'operatore
/// (<c>"BLOCCANTE — "</c>/<c>"Da verificare: "</c>/<c>"Nota: "</c>): <c>"BLOCCANTE — "</c> ferma la
/// pipeline (confidence azzerata — un blocco non è "quasi sicuro", è certo), <c>"Da verificare: "</c> la
/// segnala (comportamento IDENTICO a prima di questo punto per i 4 validatori già dichiarati <c>bloccante</c>
/// in `cqs.yaml` — verificato: la traduzione "bloccante → blocca" era già quella reale per costruzione,
/// prima ancora che gravità fosse letta qui), <c>"Nota: "</c> la rende solo informativa (nessuna penalità
/// di confidence). <b>F2.2 (22/09):</b> il codice di decisione a valle (`LiveTranslatorGenerico`,
/// App.IstruttoriaDemoWeb) non legge più questo prefisso — instrada su
/// <see cref="StatoCampo"/>/<c>GravitaValidatore</c> (<see cref="CampoEstrattoGenerico"/>), qui restituiti
/// accanto a confidence e nota. Mai un quarto prefisso o un quinto canale: un consumatore nuovo passa da
/// qui, non ne inventa uno diverso.
/// </para>
/// </summary>
internal static class TrattamentoValidatoreFormale
{
    /// <param name="gravita">La gravità dichiarata sul validatore (<c>ValidatoreFormale.Gravita</c>) — restituita invariata come <c>GravitaValidatore</c>.</param>
    /// <param name="confidenceOriginale">La confidence dichiarata dall'LLM per questo campo, prima del trattamento.</param>
    /// <param name="confidenzaMassimaSegnalazione">Il tetto di confidence per il canale "Segnala" — <c>ConfidenzaMassimaFormatoNonValido</c> del chiamante, mai una nuova costante duplicata qui.</param>
    /// <param name="motivo">Il motivo del fallimento (<see cref="EsitoValidatoreFormale.Motivo"/>).</param>
    public static (double Confidence, string Nota, StatoCampo Stato, string GravitaValidatore) PerFallimento(string gravita, double confidenceOriginale, double confidenzaMassimaSegnalazione, string? motivo) =>
        InstradamentoEsito.Instrada(gravita, statoForte: true) switch
        {
            CanaleEsito.Blocca => (0d, $"BLOCCANTE — {motivo}.", StatoCampo.FormatoNonValido, gravita),
            CanaleEsito.Segnala => (Math.Min(confidenceOriginale, confidenzaMassimaSegnalazione), $"Da verificare: {motivo}.", StatoCampo.DaVerificare, gravita),
            // Informa/Silenzio: il campo resta Presente (nessun problema reale, solo una nota) — la
            // gravità dichiarata è comunque riportata in GravitaValidatore, così un consumatore che
            // vuole distinguerla da "nessun validatore è fallito" (GravitaValidatore null) può farlo.
            CanaleEsito.Informa => (confidenceOriginale, $"Nota: {motivo}.", StatoCampo.Presente, gravita),
            // Mai raggiunto oggi: un validatore fallito è sempre uno stato "forte" (il checksum o
            // fallisce o no, nessun indeterminato) — il caso resta gestito esplicitamente, mai un
            // default silenzioso, per lo stesso principio del resto di questo meccanismo.
            CanaleEsito.Silenzio => (confidenceOriginale, $"Nota: {motivo}.", StatoCampo.Presente, gravita),
            var altro => throw new InvalidOperationException($"Canale '{altro}' non gestito per un validatore fallito."),
        };
}
