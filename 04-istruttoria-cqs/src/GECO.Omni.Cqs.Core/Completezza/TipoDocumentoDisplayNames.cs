namespace GECO.Omni.Cqs.Core;

/// <summary>Etichette leggibili dei <see cref="TipoDocumento"/>, usate nei testi generati per il cliente (richiesta di integrazione).</summary>
internal static class TipoDocumentoDisplayNames
{
    /// <summary>Restituisce l'etichetta italiana del tipo di documento.</summary>
    public static string DisplayName(this TipoDocumento tipo) => tipo switch
    {
        TipoDocumento.DocumentoIdentita => "documento d'identità",
        TipoDocumento.CodiceFiscale => "codice fiscale",
        TipoDocumento.BustaPaga => "busta paga",
        TipoDocumento.CertificazioneUnica => "Certificazione Unica (CU)",
        TipoDocumento.CertificatoStipendioQuotaCedibile => "certificato di stipendio e quota cedibile",
        TipoDocumento.ObisM => "modello OBIS/M",
        TipoDocumento.CedolinoPensione => "cedolino pensione",
        TipoDocumento.ComunicazioneCedibilitaInps => "comunicazione di cedibilità INPS",
        TipoDocumento.AllegatoB1Noipa => "Allegato B1 NoiPA",
        TipoDocumento.AttoCessioneBenestare => "atto di cessione e benestare",
        TipoDocumento.PolizzaVitaImpiego => "polizza vita e impiego",
        TipoDocumento.EstrattoConto => "estratto conto",
        TipoDocumento.Secci => "SECCI",
        TipoDocumento.ContrattoPianoAmmortamento => "contratto e piano di ammortamento",
        TipoDocumento.VisuraSicCrif => "visura SIC/CRIF",
        TipoDocumento.ConteggioEstintivo => "conteggio estintivo",
        _ => tipo.ToString(),
    };
}
