namespace GECO.Omni.Cqs;

/// <summary>
/// Catalogo documentale della CQS (§6 del documento sorgente), dalle «ancore» ad alta
/// standardizzazione (OBIS/M, Allegato B1, SECCI) ai «colli di bottiglia» a bassa standardizzazione
/// (busta paga, certificato di stipendio).
/// </summary>
public enum TipoDocumento
{
    /// <summary>Documento d'identità (CIE o equivalente).</summary>
    DocumentoIdentita,

    /// <summary>Codice fiscale / tessera sanitaria.</summary>
    CodiceFiscale,

    /// <summary>Busta paga / cedolino. Collo di bottiglia per i dipendenti privati (nessun formato legale unico).</summary>
    BustaPaga,

    /// <summary>Certificazione Unica (CU), modello ministeriale AdE.</summary>
    CertificazioneUnica,

    /// <summary>Certificato di stipendio e quota cedibile emesso dal datore privato. Il collo di bottiglia principale dei privati.</summary>
    CertificatoStipendioQuotaCedibile,

    /// <summary>Modello OBIS/M INPS (pensionati). Ancora ad alta standardizzazione.</summary>
    ObisM,

    /// <summary>Cedolino pensione INPS.</summary>
    CedolinoPensione,

    /// <summary>Comunicazione di cedibilità INPS (modulo AP107).</summary>
    ComunicazioneCedibilitaInps,

    /// <summary>Allegato B1 RGS/NoiPA — attestazione telematica della quota cedibile per gli statali, validità 60 giorni.</summary>
    AllegatoB1Noipa,

    /// <summary>Atto di cessione + notifica + benestare dell'ATC.</summary>
    AttoCessioneBenestare,

    /// <summary>Polizza obbligatoria vita (+ impiego per i dipendenti).</summary>
    PolizzaVitaImpiego,

    /// <summary>Estratto conto bancario, per il riscontro IBAN/accredito.</summary>
    EstrattoConto,

    /// <summary>SECCI — modello europeo di informativa precontrattuale.</summary>
    Secci,

    /// <summary>Contratto di finanziamento e piano di ammortamento.</summary>
    ContrattoPianoAmmortamento,

    /// <summary>Visura presso i Sistemi di Informazioni Creditizie (SIC/CRIF).</summary>
    VisuraSicCrif,

    /// <summary>Conteggio estintivo, per rinnovo/consolidamento di una cessione precedente.</summary>
    ConteggioEstintivo,
}
