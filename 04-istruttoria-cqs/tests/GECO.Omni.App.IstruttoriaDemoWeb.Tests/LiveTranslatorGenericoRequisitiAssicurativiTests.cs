using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// Blocco 3 — prova diretta, zero LLM,
/// che <c>LiveTranslatorGenerico</c> raggruppa i confronti <c>gruppo: "requisiti-assicurativi"</c> in un
/// pannello unico, distingue "non applicabile" (guardia <c>applica_per_variante</c>) da "superato"
/// (esito reale "ok" — <c>ConfrontoEngine</c> restituisce lo stesso "ok" grezzo per entrambi i casi,
/// vedi <c>ConfrontoEngine.ValutaGuardia</c>), ed estrae il riferimento normativo dalla spiegazione già
/// scritta — nessun controllo nuovo, solo lettura/instradamento di ciò che <c>valuta_confronti</c> già
/// produce. JSON sintetico che imita esattamente l'output reale del tool.
/// </summary>
public sealed class LiveTranslatorGenericoRequisitiAssicurativiTests
{
    private static readonly Confronto ConfrontoVita = new(
        "polizza-copre-vita-test", "La polizza copre il rischio di premorienza", TipoConfrontoValori.Espressione,
        null, null, null, "CoperturaVita", null, null, GravitaValori.Bloccante,
        "Art. 54 DPR 180/1950: la polizza vita obbligatoria deve coprire il rischio di premorienza (decesso) del cedente, per ogni platea.",
        Famiglia: FamigliaConfrontoValori.Quadratura, Gruppo: "requisiti-assicurativi");

    private static readonly Confronto ConfrontoCapienza = new(
        "polizza-capienza-test", "Il capitale assicurato copre l'importo finanziato", TipoConfrontoValori.Espressione,
        null, null, null, "CapitaleAssicurato >= MontanteFinanziamento", null, null, GravitaValori.Bloccante,
        "Art. 54 DPR 180/1950: la polizza vita obbligatoria deve coprire il rischio di morte del cedente per l'intero importo finanziato.",
        Famiglia: FamigliaConfrontoValori.Quadratura, Gruppo: "requisiti-assicurativi");

    private static readonly Confronto ConfrontoRischioImpiego = new(
        "polizza-rischio-impiego-test", "La polizza copre il rischio di perdita d'impiego", TipoConfrontoValori.Espressione,
        null, null, null, "CoperturaImpiego", null, null, GravitaValori.Bloccante,
        "Art. 54 DPR 180/1950: per un dipendente la polizza vita obbligatoria deve coprire anche il rischio di perdita d'impiego.",
        Famiglia: FamigliaConfrontoValori.Quadratura,
        ApplicaPerVariante: new Dictionary<string, bool> { ["dipendente-privato"] = true, ["pensionato-inps"] = false },
        Gruppo: "requisiti-assicurativi");

    private static readonly Confronto ConfrontoNotaPolicy = new(
        "polizza-nota-policy-test", "Il capitale assicurato coincide esattamente con l'importo finanziato", TipoConfrontoValori.Espressione,
        null, null, null, "abs(CapitaleAssicurato - MontanteFinanziamento) <= 0.01", null, null, GravitaValori.Attenzione,
        "Il capitale assicurato non coincide esattamente con l'importo finanziato — degno di una verifica umana.",
        Famiglia: FamigliaConfrontoValori.Quadratura, Gruppo: "requisiti-assicurativi");

    private static DefinizioneFascicolo Definizione(string variante) => new(
        1, "test", "Test", "",
        [new Variante("dipendente-privato", "Privato", true), new Variante("pensionato-inps", "Pensionato", false)],
        [], new Checklist([], new Dictionary<string, IReadOnlyList<string>>()), null, [],
        [ConfrontoVita, ConfrontoCapienza, ConfrontoRischioImpiego, ConfrontoNotaPolicy], [],
        new AmlConfig(false, null), [], [], [new PipelineNodo("crossdoc", "Confronti", CapacitaValori.Confronti, null)],
        new GiudiceConfig(null, false), new StimaManuale(0, ""));

    private static PraticaGenerica Pratica(string variante) =>
        new("p1", "tenant-1", "test", variante, [], new DateOnly(2026, 8, 31));

    private static RequisitiAssicurativiEvent Requisiti(string variante, object esiti)
    {
        var outputJson = JsonSerializer.Serialize(new
        {
            esiti,
            campo_critico_senza_corroborazione = false,
            campi_fonte_unica = Array.Empty<string>(),
            disaccordo_critico = false,
        });
        var logEntry = new ToolCallLogEntry("istruttoria", "p1", ToolCallValidationStatus.Allowed, null, 1, 1, null, null, ToolName: ValutaConfrontiTool.Name);
        var evento = new ToolCallCompleted(ValutaConfrontiTool.Name, new ToolDispatchResult("call-1", outputJson, logEntry));

        var translator = new LiveTranslatorGenerico(Pratica(variante), Definizione(variante));
        var uscita = translator.Traduci(evento);
        var (_, data) = uscita.Single(e => e.Type == "requisiti_assicurativi");
        return JsonSerializer.Deserialize<RequisitiAssicurativiEvent>(data, SseJson.Options)!;
    }

    private static readonly object EsitiCompleti = new[]
    {
        new { ConfrontoId = "polizza-copre-vita-test", Nome = ConfrontoVita.Nome, Esito = "violato", Gravita = "bloccante", Dettaglio = (string?)"CoperturaVita risulta falsa.", Famiglia = "quadratura" },
        new { ConfrontoId = "polizza-capienza-test", Nome = ConfrontoCapienza.Nome, Esito = "ok", Gravita = "bloccante", Dettaglio = (string?)null, Famiglia = "quadratura" },
        new { ConfrontoId = "polizza-rischio-impiego-test", Nome = ConfrontoRischioImpiego.Nome, Esito = "ok", Gravita = "bloccante", Dettaglio = (string?)null, Famiglia = "quadratura" },
        new { ConfrontoId = "polizza-nota-policy-test", Nome = ConfrontoNotaPolicy.Nome, Esito = "ok", Gravita = "attenzione", Dettaglio = (string?)null, Famiglia = "quadratura" },
    };

    [Fact]
    public void Requisito_violato_riporta_lo_stato_e_il_dettaglio_reale()
    {
        var r = Requisiti("dipendente-privato", EsitiCompleti);
        var riga = r.Righe.Single(x => x.Nome == ConfrontoVita.Nome);
        Assert.Equal("violato", riga.Stato);
        Assert.Equal("Art. 54 DPR 180/1950", riga.Riferimento);
        Assert.Contains("CoperturaVita", riga.Dettaglio);
    }

    [Fact]
    public void Requisito_superato_non_e_confuso_con_non_applicabile()
    {
        var r = Requisiti("dipendente-privato", EsitiCompleti);
        var riga = r.Righe.Single(x => x.Nome == ConfrontoCapienza.Nome);
        Assert.Equal("superato", riga.Stato);
    }

    [Fact]
    public void Requisito_non_applicabile_per_platea_non_diventa_superato_anche_se_lesito_grezzo_e_ok()
    {
        // ConfrontoEngine restituisce "ok" sia per un vero superamento sia per una guardia
        // applica_per_variante che esclude la platea — qui la platea e' pensionato-inps, dove il
        // rischio impiego non si applica: il traduttore deve leggere "non applicabile", non "superato",
        // anche partendo dallo stesso identico JSON "ok".
        var r = Requisiti("pensionato-inps", EsitiCompleti);
        var riga = r.Righe.Single(x => x.Nome == ConfrontoRischioImpiego.Nome);
        Assert.Equal("non-applicabile", riga.Stato);
    }

    [Fact]
    public void Nota_di_policy_senza_citazione_di_legge_non_mostra_un_riferimento_inventato()
    {
        var r = Requisiti("dipendente-privato", EsitiCompleti);
        var riga = r.Righe.Single(x => x.Nome == ConfrontoNotaPolicy.Nome);
        Assert.Null(riga.Riferimento);
    }

    [Fact]
    public void Il_gruppo_contiene_esattamente_i_confronti_taggati_gruppo_requisiti_assicurativi()
    {
        var r = Requisiti("dipendente-privato", EsitiCompleti);
        Assert.Equal(4, r.Righe.Count);
    }
}
