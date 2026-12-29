using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// D11 (21 settembre 2026): con un documento illeggibile il ramo <c>_illeggibile</c> di
/// <c>FinalizzaEstrazioneSeNecessario</c> chiudeva come <c>block</c> solo il nodo <c>ingresso</c> e lasciava
/// il nodo <c>estrazione</c> (già in <c>work</c>) senza stato terminale: la rete di sicurezza di
/// <c>EmettiEsito</c> lo scambiava per un controllo fallito e aggiungeva al motivo dell'esito la coda
/// «Errore — controllo non concluso». Zero LLM: eventi sintetici che imitano quelli reali dell'orchestratore.
/// </summary>
public sealed class LiveTranslatorGenericoDocumentoIllegibileTests
{
    private const string Messaggio = "Documento 'doc-a' (a.jpg) illeggibile in questo formato — richiesta ricarica in PDF o testo.";

    private static readonly DefinizioneFascicolo Definizione = new(
        1, "test", "Test", "", [],
        [new DocumentoDefinito("doc-a", "Documento A", "doc", new Riconoscimento(["doc-a"], null), [])],
        new Checklist([], new Dictionary<string, IReadOnlyList<string>>()), null, [], [], [],
        new AmlConfig(false, null), [], [],
        [
            new PipelineNodo("ingresso", "Ingresso e qualità", CapacitaValori.Ingresso, null),
            new PipelineNodo("lettura", "Lettura documenti", CapacitaValori.Estrazione, null),
        ],
        new GiudiceConfig(null, false), new StimaManuale(0, ""));

    private static PraticaGenerica Pratica() =>
        new("p1", "tenant-1", "test", "privato", [new DocumentoGenerico("doc-a", "doc-a", "a.jpg", "jpg", [])], new DateOnly(2026, 9, 21));

    /// <summary>Un'estrazione avviata e conclusa con l'errore «illeggibile» — poi l'esito finale. Restituisce tutti gli eventi SSE emessi.</summary>
    private static List<(string Type, string Data)> EseguiConDocumentoIllegibile()
    {
        var translator = new LiveTranslatorGenerico(Pratica(), Definizione);
        var eventi = new List<(string Type, string Data)>();
        eventi.AddRange(translator.Traduci(new ToolCallDispatched(EstraiDocumentoTool.Name, "{\"pratica_id\":\"p1\",\"documento_id\":\"doc-a\"}")));

        // F2.2 (22/09): illeggibile: true è il campo tipizzato che EstraiDocumentoTool (Istruttoria.Tools)
        // produce per un DocumentoIstruttoriaIlleggibileException — il traduttore non cerca più
        // "illeggibile"/"vuoto" nel testo di error.
        var outputJson = JsonSerializer.Serialize(new { error = Messaggio, illeggibile = true });
        var logEntry = new ToolCallLogEntry("istruttoria", "", ToolCallValidationStatus.Blocked, Messaggio, null, null, null, Messaggio, ToolName: EstraiDocumentoTool.Name);
        eventi.AddRange(translator.Traduci(new ToolCallCompleted(EstraiDocumentoTool.Name, new ToolDispatchResult("call-1", outputJson, logEntry))));

        eventi.AddRange(translator.EmettiEsitoFinale());
        return eventi;
    }

    private static Dictionary<string, (string Stato, string? Dettaglio)> StatoFinalePerNodo(IEnumerable<(string Type, string Data)> eventi)
    {
        var stati = new Dictionary<string, (string, string?)>();
        foreach (var (tipo, dati) in eventi.Where(e => e.Type == "stage"))
        {
            using var doc = JsonDocument.Parse(dati);
            var radice = doc.RootElement;
            stati[radice.GetProperty("stageId").GetString()!] =
                (radice.GetProperty("status").GetString()!, radice.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null);
        }
        return stati;
    }

    [Fact]
    public void Il_documento_illeggibile_non_aggiunge_la_coda_controllo_non_concluso()
    {
        var eventi = EseguiConDocumentoIllegibile();
        var (_, outcomeJson) = eventi.Single(e => e.Type == "outcome");
        var esito = JsonSerializer.Deserialize<OutcomeEvent>(outcomeJson, SseJson.Options)!;

        Assert.Equal("amber", esito.Cls);
        Assert.Equal("Ricarica richiesta — qualità insufficiente", esito.Title);
        Assert.DoesNotContain("controllo non concluso", esito.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("problemi indipendenti", esito.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Messaggio, esito.Reason);
    }

    [Fact]
    public void Il_nodo_lettura_ha_uno_stato_terminale_con_lo_stesso_dettaglio_dell_ingresso()
    {
        var stati = StatoFinalePerNodo(EseguiConDocumentoIllegibile());

        Assert.Equal("block", stati["ingresso"].Stato);
        Assert.Equal("block", stati["lettura"].Stato);
        Assert.Equal(stati["ingresso"].Dettaglio, stati["lettura"].Dettaglio);
        Assert.DoesNotContain("mai concluso", stati["lettura"].Dettaglio ?? "", StringComparison.OrdinalIgnoreCase);
    }
}
