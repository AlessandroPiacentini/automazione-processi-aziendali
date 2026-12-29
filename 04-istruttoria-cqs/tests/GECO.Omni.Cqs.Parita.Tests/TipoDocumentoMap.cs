using GECO.Omni.Istruttoria;
using GECO.Omni.Cqs;

namespace GECO.Omni.Cqs.Parita.Tests;

/// <summary>Traduce fra gli enum cablati (<see cref="TipoDocumento"/>/<see cref="Platea"/>) e gli id generici dichiarati in <c>data/definizioni/cqs.yaml</c> — solo per confrontare i due percorsi nel test di parità, non un componente di produzione.</summary>
internal static class TipoDocumentoMap
{
    private static readonly IReadOnlyDictionary<TipoDocumento, string> AGenerico = new Dictionary<TipoDocumento, string>
    {
        [TipoDocumento.DocumentoIdentita] = "documento-identita",
        [TipoDocumento.CodiceFiscale] = "codice-fiscale",
        [TipoDocumento.BustaPaga] = "busta-paga",
        [TipoDocumento.CertificatoStipendioQuotaCedibile] = "certificato-stipendio-quota-cedibile",
        [TipoDocumento.CertificazioneUnica] = "certificazione-unica",
        [TipoDocumento.ObisM] = "obis-m",
        [TipoDocumento.CedolinoPensione] = "cedolino-pensione",
        [TipoDocumento.ComunicazioneCedibilitaInps] = "comunicazione-cedibilita-inps",
        [TipoDocumento.AllegatoB1Noipa] = "allegato-b1-noipa",
        [TipoDocumento.AttoCessioneBenestare] = "atto-cessione-benestare",
        [TipoDocumento.PolizzaVitaImpiego] = "polizza-vita-impiego",
        [TipoDocumento.EstrattoConto] = "estratto-conto",
        [TipoDocumento.Secci] = "secci",
        [TipoDocumento.ContrattoPianoAmmortamento] = "contratto-piano-ammortamento",
        [TipoDocumento.VisuraSicCrif] = "visura-sic-crif",
        [TipoDocumento.ConteggioEstintivo] = "conteggio-estintivo",
    };

    private static readonly IReadOnlyDictionary<Platea, string> VarianteDi = new Dictionary<Platea, string>
    {
        [Platea.DipendentePrivato] = "dipendente-privato",
        [Platea.DipendentePubblicoNoiPA] = "dipendente-pubblico",
        [Platea.PensionatoInps] = "pensionato-inps",
    };

    public static string Generico(TipoDocumento tipo) => AGenerico[tipo];

    public static string Variante(Platea platea) => VarianteDi[platea];
}
