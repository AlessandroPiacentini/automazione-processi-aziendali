using System.Text.Json;
using System.Text.Json.Serialization;

namespace GECO.Omni.Cqs.Core;

/// <summary>
/// Schemi di estrazione per <see cref="TipoDocumento"/> (§6 del documento sorgente): i campi attesi
/// per ciascun documento, usati per vincolare la chiamata LLM strutturata in
/// <see cref="SchemaGuidedDocumentExtractor"/>. I nomi dei campi sono condivisi tra documenti diversi
/// quando rappresentano la stessa grandezza (es. <c>CodiceFiscale</c>, <c>TfrMaturato</c>), per
/// abilitare il riscontro incrociato di <see cref="CrossDocumentReconciler"/>.
/// </summary>
public static class DocumentExtractionSchemas
{
    private static readonly JsonSerializerOptions PromptJsonOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Restituisce lo schema dei campi attesi per il tipo di documento indicato.</summary>
    public static IReadOnlyList<CampoSchema> PerTipo(TipoDocumento tipo) => tipo switch
    {
        TipoDocumento.DocumentoIdentita =>
        [
            new("Nome", "string", true),
            new("Cognome", "string", true),
            new("LuogoNascita", "string", true),
            new("DataNascita", "date", true),
            new("Sesso", "string", false),
            new("Cittadinanza", "string", false),
            new("NumeroDocumento", "string", true),
            new("DataRilascio", "date", false),
            new("DataScadenza", "date", false),
            new("EnteRilascio", "string", false),
            new("CodiceFiscale", "string", true),
        ],

        TipoDocumento.CodiceFiscale =>
        [
            new("Nome", "string", true),
            new("Cognome", "string", true),
            new("CodiceFiscale", "string", true),
            new("DataNascita", "date", false),
            new("LuogoNascita", "string", false),
            new("NumeroTesseraSanitaria", "string", false),
        ],

        TipoDocumento.BustaPaga =>
        [
            new("RagioneSocialeDatore", "string", true),
            new("PartitaIvaDatore", "string", false),
            new("MatricolaInps", "string", false),
            new("CodiceFiscale", "string", true),
            new("MatricolaLavoratore", "string", false),
            new("DataAssunzione", "date", false),
            new("Qualifica", "string", false),
            new("Livello", "string", false),
            new("Ccnl", "string", false),
            new("TipoContratto", "string", false),
            new("PeriodoCompetenza", "string", true),
            new("RetribuzioneLorda", "decimal", true,
                "Retribuzione lorda TOTALE del periodo (totale competenze prima delle trattenute) — NON l'imponibile previdenziale, che è una base di calcolo derivata e tipicamente diversa."),
            new("NettoMensile", "decimal", true,
                "Netto in busta / netto a pagare al dipendente questo mese — NON l'imponibile previdenziale né l'imponibile IRPEF (basi di calcolo, valori diversi)."),
            new("TrattenuteInps", "decimal", false),
            new("TrattenuteIrpef", "decimal", false),
            new("CessioniODelegheInCorso", "decimal", false),
            new("TfrMaturato", "decimal", true,
                "TFR maturato COMPLESSIVO/totale accantonato fino ad oggi — NON il TFR maturato nel solo mese/periodo corrente (rateo periodico, un valore molto più piccolo, spesso solo poche decine di euro)."),
        ],

        TipoDocumento.CertificatoStipendioQuotaCedibile =>
        [
            new("RagioneSocialeDatore", "string", true),
            new("PartitaIvaDatore", "string", false),
            new("FormaGiuridica", "string", false),
            new("NumeroDipendenti", "decimal", false),
            new("AnzianitaAzienda", "string", false),
            new("MatricolaLavoratore", "string", false),
            new("DataAssunzione", "date", true),
            new("TipoContratto", "string", true),
            new("Qualifica", "string", false),
            new("Ccnl", "string", false),
            new("NettoMensile", "decimal", true,
                "Netto in busta / netto a pagare al dipendente — NON l'imponibile previdenziale né l'imponibile IRPEF."),
            new("NumeroMensilita", "decimal", false),
            new("RetribuzioneLordaAnnua", "decimal", false),
            new("QuotaCedibileDisponibile", "decimal", true,
                "Quota massima cedibile ancora disponibile per una nuova cessione del quinto (tipicamente un quinto del netto) — NON la quota già impegnata da cessioni precedenti (vedi QuotaGiaImpegnata)."),
            new("QuotaGiaImpegnata", "decimal", true,
                "Quota già impegnata da cessioni o deleghe di pagamento precedenti — NON la quota cedibile disponibile per una nuova cessione (vedi QuotaCedibileDisponibile)."),
            new("CessioniODelegheInCorso", "decimal", false),
            new("TfrMaturato", "decimal", true,
                "TFR maturato COMPLESSIVO/totale accantonato fino ad oggi — NON il TFR maturato nel solo mese/periodo corrente."),
            new("ImpegnoDatoreTrattenute", "string", false),
        ],

        TipoDocumento.CertificazioneUnica =>
        [
            new("CodiceFiscaleSostituto", "string", false),
            new("CodiceFiscale", "string", true),
            new("RedditoLavoroDipendenteIndeterminato", "decimal", false,
                "Reddito da lavoro dipendente a TEMPO INDETERMINATO — compilare solo se il rapporto è a tempo indeterminato, altrimenti lasciare null (vedi RedditoLavoroDipendenteDeterminato)."),
            new("RedditoLavoroDipendenteDeterminato", "decimal", false,
                "Reddito da lavoro dipendente a TEMPO DETERMINATO — compilare solo se il rapporto è a tempo determinato, altrimenti lasciare null (vedi RedditoLavoroDipendenteIndeterminato)."),
            new("GiorniDetrazioni", "decimal", false),
            new("RitenuteIrpef", "decimal", true),
            new("Addizionali", "decimal", false),
            new("ImponibilePrevidenziale", "decimal", false,
                "Base imponibile ai fini contributivi (per il calcolo dei contributi previdenziali) — concetto diverso dal reddito da lavoro dipendente dichiarato sopra."),
            new("ContributiPrevidenziali", "decimal", false),
            new("TfrAltreIndennita", "decimal", false),
            new("CategoriaPensione", "string", false),
            new("RedditoPensione", "decimal", false),
        ],

        TipoDocumento.ObisM or TipoDocumento.CedolinoPensione or TipoDocumento.ComunicazioneCedibilitaInps =>
        [
            new("CodiceFiscale", "string", true),
            new("NumeroPensione", "string", false),
            new("CategoriaPensione", "string", false),
            new("Decorrenza", "date", false),
            new("ImportoLordoMensile", "decimal", true,
                "Importo lordo mensile della pensione, prima delle trattenute — NON il netto mensile erogato (vedi NettoMensile)."),
            new("NettoMensile", "decimal", true,
                "Pensione netta mensile effettivamente erogata — NON l'importo lordo mensile (vedi ImportoLordoMensile)."),
            new("Tredicesima", "decimal", false),
            new("RitenuteIrpef", "decimal", false),
            new("Addizionali", "decimal", false),
            new("Detrazioni", "decimal", false),
            new("QuotaCedibile", "decimal", true,
                "Quota massima cedibile per cessione del quinto — concetto diverso dalla quota pignorabile (vincolo separato, vedi QuotaPignorabile)."),
            new("QuotaPignorabile", "decimal", false,
                "Quota massima pignorabile per pignoramento — concetto diverso dalla quota cedibile per cessione del quinto (vedi QuotaCedibile)."),
            new("CessioniODelegheInCorso", "decimal", false),
        ],

        TipoDocumento.AllegatoB1Noipa =>
        [
            new("RagioneSocialeFinanziaria", "string", true),
            new("ImportoFinanziamento", "decimal", true),
            new("DurataMesi", "decimal", true),
            new("ImportoRata", "decimal", true),
            new("CodiceFiscale", "string", true),
            new("StatoGiuridico", "string", false),
            new("Anzianita", "string", false),
            new("Inquadramento", "string", false),
            new("CessioniODelegheInCorso", "decimal", false),
            new("QuotaCedibileAttestata", "decimal", true,
                "Quota massima cedibile attestata dall'amministrazione — NON l'importo delle cessioni/deleghe già in corso (vedi CessioniODelegheInCorso)."),
            new("ValiditaGiorni", "decimal", false),
        ],

        TipoDocumento.AttoCessioneBenestare =>
        [
            new("IdentitaCedente", "string", true),
            new("IdentitaAtc", "string", true),
            new("RiferimentoContratto", "string", false),
            new("ImportoRataCeduta", "decimal", true),
            new("NumeroRate", "decimal", true),
            new("Decorrenza", "date", false),
            new("Iban", "string", false),
            new("Protocollo", "string", false),
            new("DataFirma", "date", false),
        ],

        TipoDocumento.PolizzaVitaImpiego =>
        [
            new("Compagnia", "string", true),
            new("Contraente", "string", false),
            new("Assicurato", "string", true),
            new("Coperture", "string", true),
            new("CapitaleAssicurato", "decimal", false),
            new("DurataMesi", "decimal", false),
            new("Premio", "decimal", false),
            new("RipartizionePremio", "string", false),
            new("Beneficiario", "string", false),
        ],

        TipoDocumento.EstrattoConto =>
        [
            new("Intestatario", "string", true),
            new("CodiceFiscale", "string", false),
            new("Iban", "string", true),
            new("Saldo", "decimal", false),
            new("AccreditoRicorrente", "decimal", false),
            new("AddebitiAltreRate", "decimal", false),
        ],

        TipoDocumento.Secci or TipoDocumento.ContrattoPianoAmmortamento =>
        [
            new("Finanziatore", "string", true),
            new("Intermediario", "string", false),
            new("NumeroIscrizioneOam", "string", false),
            new("ImportoTotaleCredito", "decimal", true,
                "Capitale erogato/finanziato (importo del prestito) — NON l'importo totale da restituire (vedi ImportoTotaleDovuto)."),
            new("ImportoTotaleDovuto", "decimal", false,
                "Importo TOTALE da restituire nel tempo (capitale + interessi + spese) — superiore all'importo del credito erogato, NON lo stesso valore (vedi ImportoTotaleCredito)."),
            new("Tan", "decimal", true),
            new("TaegIsc", "decimal", true),
            new("NumeroRate", "decimal", true),
            new("ImportoRata", "decimal", true),
            new("DurataMesi", "decimal", true),
            new("Decorrenza", "date", false),
            new("Scadenza", "date", false),
            new("Spese", "decimal", false),
            new("CondizioniEstinzioneAnticipata", "string", false),
            new("IbanErogazione", "string", false),
        ],

        TipoDocumento.VisuraSicCrif or TipoDocumento.ConteggioEstintivo =>
        [
            new("ElencoRapporti", "string", false),
            new("DebitoResiduo", "decimal", true,
                "Debito residuo attuale sui rapporti in essere — NON l'importo totale per l'estinzione anticipata, che può includere penali/oneri aggiuntivi (vedi ImportoTotaleEstinzione)."),
            new("QuoteNonMaturateRimborsabili", "decimal", false),
            new("ImportoTotaleEstinzione", "decimal", true,
                "Importo TOTALE necessario per l'estinzione anticipata (debito residuo + eventuali oneri) — NON il solo debito residuo (vedi DebitoResiduo)."),
            new("ValiditaGiorni", "decimal", false),
            new("IbanFinanziatoreUscente", "string", false),
        ],

        _ => throw new ArgumentOutOfRangeException(nameof(tipo), tipo, "Tipo di documento non gestito."),
    };

    /// <summary>
    /// Serializza lo schema come JSON compatto, da includere nel prompt per l'LLM.
    /// <c>descrizione</c> è omessa quando <c>null</c> (la maggioranza dei campi — il nome da solo
    /// basta) per non appesantire il prompt inutilmente.
    /// </summary>
    public static string ToPromptJson(TipoDocumento tipo) =>
        JsonSerializer.Serialize(
            PerTipo(tipo).Select(c => new { nome = c.Nome, tipo = c.Tipo, obbligatorio = c.Obbligatorio, descrizione = c.Descrizione }),
            PromptJsonOptions);
}
