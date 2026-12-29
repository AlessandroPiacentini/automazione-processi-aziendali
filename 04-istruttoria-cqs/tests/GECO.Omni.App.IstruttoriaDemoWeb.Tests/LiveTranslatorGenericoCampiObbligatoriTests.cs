using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// Punto 1, passo B / `campi[].obbligatorio` + rilevatore (`ORDINE-LAVORO-PRODOTTO-CQS.md`, 31 agosto
/// 2026) — prova diretta, eseguita dal vivo (zero LLM: JSON sintetico che imita esattamente l'output
/// reale di <c>valuta_confronti</c>), che <c>LiveTranslatorGenerico.SuValutaConfrontiCompletato</c>
/// instrada correttamente <c>campi_obbligatori_mancanti</c> secondo la gravità di ciascuna voce, via
/// <c>InstradamentoEsito</c> — stesso principio già provato per i validatori
/// (<c>LiveTranslatorGenericoValidatoriTests</c>), qui sul terzo produttore.
/// </summary>
public sealed class LiveTranslatorGenericoCampiObbligatoriTests
{
    private static readonly DefinizioneFascicolo Definizione = new(
        1, "test", "Test", "", [],
        [new DocumentoDefinito("doc-a", "Documento A", "doc", new Riconoscimento(["doc-a"], null), [])],
        new Checklist([], new Dictionary<string, IReadOnlyList<string>>()), null, [], [], [],
        new AmlConfig(false, null), [], [], [new PipelineNodo("confronti", "Confronti", CapacitaValori.Confronti, null)],
        new GiudiceConfig(null, false), new StimaManuale(0, ""));

    private static PraticaGenerica Pratica() =>
        new("p1", "tenant-1", "test", "privato", [new DocumentoGenerico("doc-a", "doc-a", "a.pdf", "pdf", [])], new DateOnly(2026, 8, 31));

    private static ToolCallCompleted EventoConfronti(string campo, string documento, string gravita)
    {
        var outputJson = JsonSerializer.Serialize(new
        {
            esiti = Array.Empty<object>(),
            campo_critico_senza_corroborazione = false,
            campi_fonte_unica = Array.Empty<string>(),
            disaccordo_critico = false,
            disaccordi_bloccanti = Array.Empty<object>(),
            disaccordi_informativi = Array.Empty<object>(),
            campi_obbligatori_mancanti = new[]
            {
                new { campo, documento, gravita, dettaglio = $"Campo obbligatorio '{campo}' non presente nel documento '{documento}'." },
            },
        });
        var logEntry = new ToolCallLogEntry("istruttoria", "p1", ToolCallValidationStatus.Allowed, null, 1, 1, null, null, ToolName: ValutaConfrontiTool.Name);
        return new ToolCallCompleted(ValutaConfrontiTool.Name, new ToolDispatchResult("call-1", outputJson, logEntry));
    }

    private static OutcomeEvent EsitoDopo(ToolCallCompleted evento)
    {
        var translator = new LiveTranslatorGenerico(Pratica(), Definizione);
        translator.Traduci(evento);
        var uscita = translator.EmettiEsitoFinale();
        var (_, outcomeJson) = uscita.Single(e => e.Type == "outcome");
        return JsonSerializer.Deserialize<OutcomeEvent>(outcomeJson, SseJson.Options)!;
    }

    [Fact]
    public void Gravita_bloccante_ferma_la_pipeline_e_nomina_il_campo()
    {
        var esito = EsitoDopo(EventoConfronti("CapitaleTest", "doc-a", GravitaValori.Bloccante));

        Assert.Equal("red", esito.Cls);
        Assert.Equal("Bloccato — campo obbligatorio mancante", esito.Title);
        Assert.Contains(esito.Evidence, e => e.K == "CapitaleTest");
    }

    [Fact]
    public void Gravita_attenzione_segnala_senza_bloccare()
    {
        var esito = EsitoDopo(EventoConfronti("CapitaleTest", "doc-a", GravitaValori.Attenzione));

        Assert.NotEqual("Bloccato — campo obbligatorio mancante", esito.Title);
        Assert.NotNull(esito.Segnalazioni);
        Assert.Contains(esito.Segnalazioni!, e => e.K == "CapitaleTest");
        Assert.True(esito.Informazioni is null || !esito.Informazioni.Any(e => e.K == "CapitaleTest"));
    }

    [Fact]
    public void Gravita_informativa_informa_senza_bloccare_e_senza_segnalare()
    {
        var esito = EsitoDopo(EventoConfronti("CapitaleTest", "doc-a", GravitaValori.Informativa));

        Assert.NotEqual("Bloccato — campo obbligatorio mancante", esito.Title);
        Assert.True(esito.Segnalazioni is null || esito.Segnalazioni.Count == 0);
        Assert.NotNull(esito.Informazioni);
        Assert.Contains(esito.Informazioni!, e => e.K == "CapitaleTest");
    }

    [Fact]
    public void Nessun_campo_mancante_non_produce_segnalazione_ne_informazione_ne_blocco()
    {
        var outputJson = JsonSerializer.Serialize(new
        {
            esiti = Array.Empty<object>(),
            campo_critico_senza_corroborazione = false,
            campi_fonte_unica = Array.Empty<string>(),
            disaccordo_critico = false,
            disaccordi_bloccanti = Array.Empty<object>(),
            disaccordi_informativi = Array.Empty<object>(),
            campi_obbligatori_mancanti = Array.Empty<object>(),
        });
        var logEntry = new ToolCallLogEntry("istruttoria", "p1", ToolCallValidationStatus.Allowed, null, 1, 1, null, null, ToolName: ValutaConfrontiTool.Name);
        var evento = new ToolCallCompleted(ValutaConfrontiTool.Name, new ToolDispatchResult("call-1", outputJson, logEntry));

        var esito = EsitoDopo(evento);

        Assert.NotEqual("Bloccato — campo obbligatorio mancante", esito.Title);
        Assert.True(esito.Segnalazioni is null || esito.Segnalazioni.Count == 0);
        Assert.True(esito.Informazioni is null || esito.Informazioni.Count == 0);
    }
}
