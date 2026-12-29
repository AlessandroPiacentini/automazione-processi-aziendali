using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// Blocco 2 — prova diretta, zero LLM,
/// che <c>LiveTranslatorGenerico</c> legge <c>passaggi</c> (già prodotti da
/// <c>QuotaCedibileCalculator</c>/<c>EseguiCalcoloTool</c>, mai ricalcolati) e risolve l'origine di ogni
/// passaggio di ingresso al nome del documento — "calcolato" per un passaggio derivato, mai un'origine
/// mancante. JSON sintetico che imita esattamente l'output reale di <c>esegui_calcolo</c>.
/// </summary>
public sealed class LiveTranslatorGenericoCalcoloTests
{
    private static readonly DefinizioneFascicolo Definizione = new(
        1, "test", "Test", "", [],
        [
            new DocumentoDefinito("doc-a", "Documento A", "doc", new Riconoscimento(["a"], null), []),
            new DocumentoDefinito("doc-b", "Documento B", "doc", new Riconoscimento(["b"], null), []),
            new DocumentoDefinito("doc-c", "Documento C", "doc", new Riconoscimento(["c"], null), []),
        ],
        new Checklist([], new Dictionary<string, IReadOnlyList<string>>()), null, [], [], [],
        new AmlConfig(false, null), [], [], [], new GiudiceConfig(null, false), new StimaManuale(0, ""));

    private static PraticaGenerica Pratica() => new("p1", "tenant-1", "test", "privato", [], new DateOnly(2026, 8, 31));

    private static CalcoloEvent Calcolo(object passaggi, object uscite, string? motivo = null)
    {
        var outputJson = JsonSerializer.Serialize(new
        {
            calcolo_id = "quota-cedibile",
            uscite,
            passaggi,
            motivo,
        });
        var logEntry = new ToolCallLogEntry("istruttoria", "p1", ToolCallValidationStatus.Allowed, null, 1, 1, null, null, ToolName: EseguiCalcoloTool.Name);
        var evento = new ToolCallCompleted(EseguiCalcoloTool.Name, new ToolDispatchResult("call-1", outputJson, logEntry));

        var translator = new LiveTranslatorGenerico(Pratica(), Definizione);
        var uscita = translator.Traduci(evento);
        var (_, data) = uscita.Single(e => e.Type == "calcolo");
        return JsonSerializer.Deserialize<CalcoloEvent>(data, SseJson.Options)!;
    }

    [Fact]
    public void Passaggio_di_ingresso_con_un_solo_documento_mostra_il_suo_nome()
    {
        var c = Calcolo(
            new[] { new { Nome = "NettoMensileCertificato", Descrizione = "Reddito netto — dato in ingresso.", Valore = 1500m, origine = new[] { "doc-a" } } },
            new { RataMassima = 300m });

        Assert.Equal("Documento A", c.Passaggi[0].Origine);
    }

    [Fact]
    public void Passaggio_corroborato_da_piu_documenti_li_elenca_tutti()
    {
        var c = Calcolo(
            new[] { new { Nome = "CessioniODelegheInCorso", Descrizione = "Dato in ingresso.", Valore = 100m, origine = new[] { "doc-b", "doc-c" } } },
            new { RataMassima = 300m });

        Assert.Equal("Documento B, corroborato da Documento C", c.Passaggi[0].Origine);
    }

    [Fact]
    public void Passaggio_calcolato_senza_origine_mostra_calcolato()
    {
        var c = Calcolo(
            new[] { new { Nome = "Rata massima (1/5 del netto)", Descrizione = "Il 20% del netto.", Valore = 300m, origine = (string[]?)null } },
            new { RataMassima = 300m });

        Assert.Equal("calcolato", c.Passaggi[0].Origine);
    }

    [Fact]
    public void Uscite_e_motivo_arrivano_intatti()
    {
        var c = Calcolo(
            Array.Empty<object>(),
            new { RataMassima = 0m },
            motivo: "Dato necessario non disponibile: reddito netto mensile.");

        Assert.Equal("0.00", c.Uscite["RataMassima"]);
        Assert.Equal("Dato necessario non disponibile: reddito netto mensile.", c.Motivo);
    }
}
