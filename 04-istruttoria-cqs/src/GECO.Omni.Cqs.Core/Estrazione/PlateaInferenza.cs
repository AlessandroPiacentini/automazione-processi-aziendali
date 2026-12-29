namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Deduce la <see cref="Platea"/> di una pratica dai <see cref="TipoDocumento"/> già riconosciuti nei
/// documenti caricati — serve al percorso di caricamento libero del portale demo, dove la platea non
/// arriva da un manifest (come per <c>GalleriaCasiLoader</c>) ma va indovinata dai documenti stessi:
/// solo una platea produce ciascuno dei documenti "ancora" (§2/§6 del documento sorgente, stessi
/// segnali usati da <see cref="DocumentTypeClassifier"/>).
/// </summary>
public static class PlateaInferenza
{
    /// <summary>
    /// Ancore ad alta standardizzazione, una sola per platea: chi ha un OBIS/M o un cedolino/comunicazione
    /// INPS è un pensionato; chi ha l'Allegato B1 NoiPA è un dipendente pubblico; il resto è trattato come
    /// dipendente privato (piazza di default: è anche la platea col collo di bottiglia più vario, §6).
    /// </summary>
    public static Platea Deduci(IEnumerable<TipoDocumento> tipiRiconosciuti)
    {
        var tipi = tipiRiconosciuti as ICollection<TipoDocumento> ?? tipiRiconosciuti.ToList();

        if (tipi.Any(t => t is TipoDocumento.ObisM or TipoDocumento.CedolinoPensione or TipoDocumento.ComunicazioneCedibilitaInps))
            return Platea.PensionatoInps;

        if (tipi.Any(t => t is TipoDocumento.AllegatoB1Noipa))
            return Platea.DipendentePubblicoNoiPA;

        return Platea.DipendentePrivato;
    }
}
