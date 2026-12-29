using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using GECO.Omni.Cqs.Core.Validazione;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests.Validazione;

public class FieldFormatValidatorTests
{
    // Persona fittizia riusata in tutto il repo (già checksum-valido, verificato — vedi
    // tools/GECO.Omni.CqsCorpusGenerator/CLAUDE.md). Decodifica: nato 1980-01-01, maschio (giorno 01, non >40).
    private const string CfValidoMarioRossi = "RSSMRA80A01H501U";

    [Fact]
    public void Codice_fiscale_valido_passa_la_validazione()
    {
        var esito = FieldFormatValidator.ValidaCodiceFiscale(CfValidoMarioRossi, []);
        Assert.True(esito.Valido);
        Assert.Null(esito.Motivo);
    }

    [Fact]
    public void Codice_fiscale_con_carattere_di_controllo_errato_non_passa()
    {
        var esito = FieldFormatValidator.ValidaCodiceFiscale("RSSMRA80A01H501X", []);
        Assert.False(esito.Valido);
        Assert.Contains("carattere di controllo", esito.Motivo);
    }

    [Theory]
    [InlineData("troppo-corto")]
    [InlineData("RSSMRA80A01H501UU")] // 17 caratteri
    [InlineData("1234567890123456")] // tutto numerico, non rispetta il pattern
    public void Codice_fiscale_mal_formato_non_passa(string valore)
    {
        var esito = FieldFormatValidator.ValidaCodiceFiscale(valore, []);
        Assert.False(esito.Valido);
        Assert.Contains("formato", esito.Motivo);
    }

    [Fact]
    public void Coerenza_anagrafica_cf_data_nascita_coerente_non_segnala_nulla()
    {
        var campi = new[] { new CampoEstratto("DataNascita", "1980-01-01", 0.9, "doc-1") };
        var esito = FieldFormatValidator.ValidaCodiceFiscale(CfValidoMarioRossi, campi);
        Assert.True(esito.Valido);
    }

    [Fact]
    public void Coerenza_anagrafica_cf_data_nascita_incoerente_non_passa()
    {
        var campi = new[] { new CampoEstratto("DataNascita", "1985-05-05", 0.9, "doc-1") };
        var esito = FieldFormatValidator.ValidaCodiceFiscale(CfValidoMarioRossi, campi);
        Assert.False(esito.Valido);
        Assert.Contains("data di nascita", esito.Motivo);
    }

    [Fact]
    public void Coerenza_anagrafica_cf_sesso_coerente_non_segnala_nulla()
    {
        var campi = new[] { new CampoEstratto("Sesso", "M", 0.9, "doc-1") };
        var esito = FieldFormatValidator.ValidaCodiceFiscale(CfValidoMarioRossi, campi);
        Assert.True(esito.Valido);
    }

    [Fact]
    public void Coerenza_anagrafica_cf_sesso_incoerente_non_passa()
    {
        var campi = new[] { new CampoEstratto("Sesso", "F", 0.9, "doc-1") };
        var esito = FieldFormatValidator.ValidaCodiceFiscale(CfValidoMarioRossi, campi);
        Assert.False(esito.Valido);
        Assert.Contains("sesso", esito.Motivo);
    }

    /// <summary>
    /// R4: stesso bug di <see cref="Data_in_formato_italiano_con_giorno_maggiore_di_12_e_plausibile"/>
    /// ma per la coerenza anagrafica — un CF con giorno di nascita 25 confrontato con "25/03/1980"
    /// (dd/MM/yyyy) deve risultare coerente, non fallire perché letto come mese 25 inesistente.
    /// </summary>
    [Fact]
    public void Coerenza_anagrafica_con_giorno_maggiore_di_12_in_formato_italiano_e_coerente()
    {
        const string cfConGiorno25 = "RSSMRA80C25H501N"; // decodifica: 1980-03-25, maschio
        var esito = FieldFormatValidator.ValidaCoerenzaAnagrafica(cfConGiorno25, "25/03/1980", null);
        Assert.Null(esito);
    }

    [Fact]
    public void Coerenza_anagrafica_senza_data_nascita_ne_sesso_non_ha_nulla_da_confrontare()
    {
        var esito = FieldFormatValidator.ValidaCoerenzaAnagrafica(CfValidoMarioRossi, null, null);
        Assert.Null(esito);
    }

    [Fact]
    public void Iban_valido_passa_la_validazione()
    {
        var esito = FieldFormatValidator.ValidaIban("IT60X0542811101000000123456");
        Assert.True(esito.Valido);
    }

    [Fact]
    public void Iban_con_checksum_errato_non_passa()
    {
        var esito = FieldFormatValidator.ValidaIban("IT61X0542811101000000123456");
        Assert.False(esito.Valido);
        Assert.Contains("checksum IBAN", esito.Motivo);
    }

    [Fact]
    public void Iban_mal_formato_non_passa()
    {
        var esito = FieldFormatValidator.ValidaIban("non-un-iban");
        Assert.False(esito.Valido);
    }

    [Fact]
    public void Data_plausibile_passa()
    {
        Assert.True(FieldFormatValidator.ValidaData("2020-01-01").Valido);
    }

    /// <summary>
    /// R4: bug reale trovato con un caso della galleria — <c>DateTime.TryParse</c> con
    /// <c>CultureInfo.InvariantCulture</c> legge le date nel pattern breve US (MM/dd/yyyy), quindi
    /// una data italiana con giorno &gt;12 andava in errore invece di essere letta correttamente.
    /// </summary>
    [Fact]
    public void Data_in_formato_italiano_con_giorno_maggiore_di_12_e_plausibile()
    {
        var esito = FieldFormatValidator.ValidaData("31/12/2020");
        Assert.True(esito.Valido, esito.Motivo);
    }

    [Fact]
    public void Data_non_interpretabile_non_passa()
    {
        var esito = FieldFormatValidator.ValidaData("non-una-data");
        Assert.False(esito.Valido);
        Assert.Contains("non interpretabile", esito.Motivo);
    }

    [Theory]
    [InlineData("1850-01-01")]
    [InlineData("2200-01-01")]
    public void Data_con_anno_fuori_intervallo_plausibile_non_passa(string valore)
    {
        var esito = FieldFormatValidator.ValidaData(valore);
        Assert.False(esito.Valido);
        Assert.Contains("intervallo plausibile", esito.Motivo);
    }

    [Theory]
    [InlineData("1234.56")]
    [InlineData("1.234,56")]
    [InlineData("0")]
    public void Importo_plausibile_passa(string valore)
    {
        Assert.True(FieldFormatValidator.ValidaImporto(valore).Valido);
    }

    [Fact]
    public void Importo_non_numerico_non_passa()
    {
        Assert.False(FieldFormatValidator.ValidaImporto("non-un-numero").Valido);
    }

    [Fact]
    public void Importo_negativo_non_passa()
    {
        var esito = FieldFormatValidator.ValidaImporto("-100.00");
        Assert.False(esito.Valido);
        Assert.Contains("negativo", esito.Motivo);
    }

    [Fact]
    public void Importo_sopra_la_soglia_di_plausibilita_non_passa()
    {
        var esito = FieldFormatValidator.ValidaImporto("50000000.00");
        Assert.False(esito.Valido);
        Assert.Contains("soglia di plausibilità", esito.Motivo);
    }

    [Fact]
    public void Dispatcher_valida_per_nome_campo_codice_fiscale_anche_se_tipo_dichiarato_e_string()
    {
        var schema = new CampoSchema("CodiceFiscale", "string", true);
        var esito = FieldFormatValidator.Valida(schema, "RSSMRA80A01H501X", []);
        Assert.NotNull(esito);
        Assert.False(esito!.Value.Valido);
    }

    [Fact]
    public void Dispatcher_valida_i_campi_iban_per_nome_anche_se_diverso_da_semplicemente_Iban()
    {
        var schema = new CampoSchema("IbanErogazione", "string", false);
        var esito = FieldFormatValidator.Valida(schema, "non-un-iban", []);
        Assert.NotNull(esito);
        Assert.False(esito!.Value.Valido);
    }

    [Fact]
    public void Dispatcher_non_ha_regole_per_campi_di_testo_libero()
    {
        var schema = new CampoSchema("Qualifica", "string", false);
        var esito = FieldFormatValidator.Valida(schema, "Impiegato", []);
        Assert.Null(esito);
    }

    [Fact]
    public void Dispatcher_non_applica_il_checksum_cf_al_codice_fiscale_del_sostituto_dimposta()
    {
        // CodiceFiscaleSostituto può essere una PIVA/entità giuridica, non uno schema CF a 16
        // caratteri — il dispatcher fa match sul nome esatto "CodiceFiscale", non su "Contains".
        var schema = new CampoSchema("CodiceFiscaleSostituto", "string", false);
        var esito = FieldFormatValidator.Valida(schema, "INPS0000000000", []);
        Assert.Null(esito);
    }

    // R6-bis Fix 1: TfrMaturato "sicuro e sbagliato" — il
    // modello prendeva "TFR maturato nel periodo" (un rateo piccolo) invece di "TFR maturato
    // complessivo" (il campo atteso), sempre a confidence 1.0, su tutte le buste paga pulite di R6.
    // Prova deterministica del meccanismo che ora lo intercetta, indipendente dal corpus/dal modello.

    [Fact]
    public void TfrMaturato_inferiore_al_netto_mensile_viene_segnalato_come_implausibile()
    {
        var campi = new[] { new CampoEstratto("NettoMensile", "1507.00", 0.95, "doc-busta") };
        var esito = FieldFormatValidator.ValidaTfrMaturato("68.11", campi);
        Assert.False(esito.Valido);
        Assert.Contains("rateo", esito.Motivo);
    }

    [Fact]
    public void TfrMaturato_superiore_al_netto_mensile_e_plausibile()
    {
        var campi = new[] { new CampoEstratto("NettoMensile", "1507.00", 0.95, "doc-busta") };
        var esito = FieldFormatValidator.ValidaTfrMaturato("3269.42", campi);
        Assert.True(esito.Valido);
    }

    [Fact]
    public void TfrMaturato_senza_netto_mensile_nello_stesso_documento_resta_solo_validazione_di_importo()
    {
        // Nessun NettoMensile da confrontare (es. CertificatoStipendioQuotaCedibile letto da solo,
        // fuori pratica): nessun confronto possibile, non un fallimento — la regola di plausibilità
        // è condizionale, non obbligatoria.
        var esito = FieldFormatValidator.ValidaTfrMaturato("68.11", []);
        Assert.True(esito.Valido);
    }

    [Fact]
    public void Dispatcher_valida_tfr_maturato_per_nome_anche_se_il_netto_e_lunico_altro_campo()
    {
        var schema = new CampoSchema("TfrMaturato", "decimal", true);
        var campi = new[] { new CampoEstratto("NettoMensile", "1826.00", 0.9, "doc-certificato") };
        var esito = FieldFormatValidator.Valida(schema, "26.58", campi);
        Assert.NotNull(esito);
        Assert.False(esito!.Value.Valido);
    }
}
