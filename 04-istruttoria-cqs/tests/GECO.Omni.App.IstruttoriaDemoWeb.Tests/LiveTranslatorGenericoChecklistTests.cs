using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// Blocco 1 — prova diretta, zero LLM,
/// che <c>LiveTranslatorGenerico</c> emette l'evento <c>checklist</c> con le quattro informazioni
/// richieste: variante dedotta (e da quale documento), ogni documento richiesto con lo stato reale
/// (presente/mancante/scaduto — qui riusando l'esito già calcolato da <c>valuta_confronti</c>, non
/// ricalcolato), e i documenti fuori checklist a parte. JSON sintetico che imita esattamente l'output
/// reale di <c>valuta_confronti</c>/<c>verifica_completezza</c> (vedi <c>ValutaConfrontiTool</c>/
/// <c>VerificaCompletezzaTool</c>).
/// </summary>
public sealed class LiveTranslatorGenericoChecklistTests
{
    private static readonly DefinizioneFascicolo Definizione = new(
        1, "test", "Test", "",
        [new Variante("privato", "Privato", true)],
        [
            new DocumentoDefinito("doc-a", "Documento A", "doc", new Riconoscimento(["doc-a"], null), []),
            new DocumentoDefinito("doc-b", "Documento B", "doc", new Riconoscimento(["doc-b"], null), []),
            new DocumentoDefinito("doc-scad", "Documento con scadenza", "doc", new Riconoscimento(["doc-scad"], null),
                [new CampoDefinito("data-scadenza", "DataScadenza", TipoCampoValori.Data, false, false, null, PeriodoValori.Puntuale)]),
        ],
        new Checklist(["doc-a", "doc-b", "doc-scad"], new Dictionary<string, IReadOnlyList<string>>()),
        new DeduzioneVariante([new RegolaDeduzione("doc-scad", "privato")], "privato"),
        [],
        [new Confronto("scad-1", "Il documento con scadenza non è scaduto", TipoConfrontoValori.Espressione, null, null, null,
            "DataScadenza >= DataIstruttoria", null, null, GravitaValori.Bloccante, null, Famiglia: FamigliaConfrontoValori.Scadenza)],
        [],
        new AmlConfig(false, null), [], [], [
            new PipelineNodo("confronti", "Confronti", CapacitaValori.Confronti, null),
            new PipelineNodo("calcoli-completezza", "Calcoli e completezza", CapacitaValori.CalcoliCompletezza, null),
        ],
        new GiudiceConfig(null, false), new StimaManuale(0, ""));

    private static PraticaGenerica Pratica() => new("p1", "tenant-1", "test", "privato",
        [new DocumentoGenerico("doc-a", "doc-a", "a.pdf", "pdf", []), new DocumentoGenerico("doc-scad", "doc-scad", "s.pdf", "pdf", [])],
        new DateOnly(2026, 8, 31));

    private static ToolCallCompleted EventoConfronti()
    {
        var outputJson = JsonSerializer.Serialize(new
        {
            esiti = new[]
            {
                new { ConfrontoId = "scad-1", Nome = "Il documento con scadenza non è scaduto", Esito = "violato", Gravita = "bloccante", Dettaglio = "DataScadenza (2020-01-01) < DataIstruttoria (2026-08-31).", Famiglia = "scadenza" },
            },
            campo_critico_senza_corroborazione = false,
            campi_fonte_unica = Array.Empty<string>(),
            disaccordo_critico = false,
            disaccordi_bloccanti = Array.Empty<object>(),
            disaccordi_informativi = Array.Empty<object>(),
            campi_obbligatori_mancanti = Array.Empty<object>(),
        });
        var logEntry = new ToolCallLogEntry("istruttoria", "p1", ToolCallValidationStatus.Allowed, null, 1, 1, null, null, ToolName: ValutaConfrontiTool.Name);
        return new ToolCallCompleted(ValutaConfrontiTool.Name, new ToolDispatchResult("call-1", outputJson, logEntry));
    }

    private static ToolCallCompleted EventoCompletezza()
    {
        var outputJson = JsonSerializer.Serialize(new
        {
            tenant_id = "tenant-1",
            completa = false,
            mancanti = new[] { "doc-b" },
            richiesta_integrazione_testo = "manca doc-b",
            richiesti = new[] { "doc-a", "doc-b", "doc-scad" },
            presenti = new[] { "doc-a", "doc-scad" },
            inattesi = new[] { "doc-x" },
        });
        var logEntry = new ToolCallLogEntry("istruttoria", "p1", ToolCallValidationStatus.Allowed, null, 1, 1, null, null, ToolName: VerificaCompletezzaTool.Name);
        return new ToolCallCompleted(VerificaCompletezzaTool.Name, new ToolDispatchResult("call-2", outputJson, logEntry));
    }

    private static ChecklistEvent Checklist()
    {
        var translator = new LiveTranslatorGenerico(Pratica(), Definizione);
        translator.Traduci(EventoConfronti());
        var uscita = translator.Traduci(EventoCompletezza());
        var (_, data) = uscita.Single(e => e.Type == "checklist");
        return JsonSerializer.Deserialize<ChecklistEvent>(data, SseJson.Options)!;
    }

    [Fact]
    public void Variante_dedotta_nomina_il_documento_che_lha_determinata()
    {
        var c = Checklist();
        Assert.Equal("privato", c.Variante);
        Assert.Equal("Documento con scadenza", c.VarianteDedottaDa);
    }

    [Fact]
    public void Documento_presente_senza_problemi_risulta_presente()
    {
        var c = Checklist();
        var riga = c.Richiesti.Single(r => r.DocId == "doc-a");
        Assert.Equal("presente", riga.Stato);
        Assert.Null(riga.Dettaglio);
    }

    [Fact]
    public void Documento_mancante_risulta_mancante()
    {
        var c = Checklist();
        var riga = c.Richiesti.Single(r => r.DocId == "doc-b");
        Assert.Equal("mancante", riga.Stato);
    }

    [Fact]
    public void Documento_scaduto_riusa_lesito_gia_calcolato_da_valuta_confronti_con_la_data_che_lo_motiva()
    {
        var c = Checklist();
        var riga = c.Richiesti.Single(r => r.DocId == "doc-scad");
        Assert.Equal("scaduto", riga.Stato);
        Assert.NotNull(riga.Dettaglio);
        Assert.Contains("DataScadenza", riga.Dettaglio);
    }

    [Fact]
    public void Documento_fuori_checklist_risulta_inatteso_separato_dai_richiesti()
    {
        var c = Checklist();
        Assert.DoesNotContain(c.Richiesti, r => r.DocId == "doc-x");
        var inatteso = c.Inattesi.Single();
        Assert.Equal("doc-x", inatteso.DocId);
        Assert.Equal("inatteso", inatteso.Stato);
    }
}
