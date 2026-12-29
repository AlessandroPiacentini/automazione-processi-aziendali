using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// Correzione "controllo non concluso" (1 settembre 2026, ORDINE-LAVORO-PRODOTTO-CQS.md). Diagnosi
/// verificata coi log reali (Debug, <c>AgentOrchestrator</c>): quando il modello dispaccia più tool nello
/// STESSO turno (es. <c>valuta_confronti</c> + <c>valuta_coerenza</c> — osservato dal vivo, "Turn 2:
/// dispatching 5 tool call(s)"), l'orchestratore attende l'INTERO batch (<c>Task.WhenAll</c>, corretto il
/// 31 agosto) prima di produrre un solo <c>ToolCallCompleted</c> — il giudice non è mai "ancora in volo"
/// quando l'esito viene finalizzato. Il difetto vero era nel CONSUMO: gli eventi di completamento di
/// quel turno arrivano nell'ordine dell'array <c>tool_calls</c> deciso dal modello, non nell'ordine di
/// completamento reale — se <c>valuta_confronti</c> (bloccante) viene processato PRIMA di
/// <c>valuta_coerenza</c> nello stesso batch, la vecchia guardia <c>if (_pipelineBloccata) return;</c>
/// scartava il risultato del giudice — già arrivato, già calcolato — producendo "Errore — controllo non
/// concluso" al posto della sua vera valutazione. Questo test forza esattamente quello scenario e
/// verifica che l'esito finale contenga la conclusione di ENTRAMBI i nodi del batch — deve fallire se
/// qualcuno reintroduce la vecchia guardia unica.
/// </summary>
public sealed class LiveTranslatorGenericoBatchNonConclusoTests
{
    private static readonly DefinizioneFascicolo Definizione = new(
        1, "test", "Test", "", [],
        [new DocumentoDefinito("doc-a", "Documento A", "doc", new Riconoscimento(["doc-a"], null), [])],
        new Checklist([], new Dictionary<string, IReadOnlyList<string>>()), null, [], [], [],
        new AmlConfig(false, null), [], [],
        [
            new PipelineNodo("confronti", "Riscontro tra documenti", CapacitaValori.Confronti, null),
            new PipelineNodo("giudice", "Coerenza (giudice AI)", CapacitaValori.Giudice, null),
        ],
        new GiudiceConfig("rubrica-test", Attivo: true, Gravita: GravitaValori.Attenzione),
        new StimaManuale(0, ""));

    private static PraticaGenerica Pratica() =>
        new("p1", "tenant-1", "test", "privato", [new DocumentoGenerico("doc-a", "doc-a", "a.pdf", "pdf", [])], new DateOnly(2026, 9, 1));

    private static ToolCallDispatched Dispatch(string toolName) => new(toolName, "{}");

    private static ToolCallCompleted CompletamentoConfrontiBloccante()
    {
        var outputJson = JsonSerializer.Serialize(new
        {
            campo_critico_senza_corroborazione = false,
            disaccordo_critico = false,
            esiti = new[]
            {
                new
                {
                    Nome = "ragione-sociale-datore-coerente",
                    Esito = "violato",
                    Gravita = GravitaValori.Bloccante,
                    Dettaglio = "Campo 'RagioneSocialeDatore' non è uguale su tutti i documenti.",
                    Famiglia = FamigliaConfrontoValori.Disaccordo,
                },
            },
        });
        var logEntry = new ToolCallLogEntry("istruttoria", "p1", ToolCallValidationStatus.Allowed, null, 1, 1, null, null, ToolName: ValutaConfrontiTool.Name);
        return new ToolCallCompleted(ValutaConfrontiTool.Name, new ToolDispatchResult("call-confronti", outputJson, logEntry));
    }

    private static ToolCallCompleted CompletamentoGiudiceConReale(bool coerente)
    {
        var outputJson = JsonSerializer.Serialize(new
        {
            coerente,
            motivazioni = coerente ? Array.Empty<string>() : ["L'importo dichiarato è plausibile per la qualifica."],
            incongruenze = Array.Empty<string>(),
        });
        var logEntry = new ToolCallLogEntry("istruttoria", "p1", ToolCallValidationStatus.Allowed, null, 1, 1, null, null, ToolName: ValutaCoerenzaTool.Name);
        return new ToolCallCompleted(ValutaCoerenzaTool.Name, new ToolDispatchResult("call-giudice", outputJson, logEntry));
    }

    [Fact]
    public void Fratello_di_batch_gia_arrivato_viene_elaborato_non_scartato_dal_blocco_di_un_altro_nodo_dello_stesso_turno()
    {
        var translator = new LiveTranslatorGenerico(Pratica(), Definizione);

        // Un solo turno: entrambi i tool dispatchati insieme (come osservato dal vivo), poi entrambi
        // completati — valuta_confronti (bloccante) processato PRIMA di valuta_coerenza, stesso ordine
        // dell'array tool_calls che ha innescato il difetto in produzione.
        translator.Traduci(new TurnStarted(1, 30));
        translator.Traduci(Dispatch(ValutaConfrontiTool.Name));
        translator.Traduci(Dispatch(ValutaCoerenzaTool.Name));
        translator.Traduci(CompletamentoConfrontiBloccante());
        translator.Traduci(CompletamentoGiudiceConReale(coerente: false));

        var uscita = translator.EmettiEsitoFinale();
        var (_, outcomeJson) = uscita.Single(e => e.Type == "outcome");
        var esito = JsonSerializer.Deserialize<OutcomeEvent>(outcomeJson, SseJson.Options)!;

        Assert.Equal("red", esito.Cls);
        Assert.Equal("Bloccato — disaccordo tra documenti", esito.Title);

        // Il difetto storico: un "problema indipendente" fantasma su un nodo il cui risultato era in
        // realtà già arrivato.
        Assert.DoesNotContain("controllo non concluso", esito.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("mai concluso", esito.Reason, StringComparison.OrdinalIgnoreCase);

        // Prova diretta che il risultato REALE del giudice (non uno scarto) è stato incorporato.
        Assert.NotNull(esito.Segnalazioni);
        Assert.Contains(esito.Segnalazioni!, e => e.V.Contains("plausibile per la qualifica", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Dispatch_di_un_nuovo_tool_in_un_turno_successivo_a_un_blocco_gia_noto_resta_ignorato()
    {
        // Comportamento invariato (P0, "stop che non fermava"): se il blocco è avvenuto in un turno
        // PRECEDENTE, un nuovo dispatch nel turno successivo non deve produrre né stage né audit — la
        // correzione di oggi riguarda solo i fratelli dello STESSO turno del blocco.
        var translator = new LiveTranslatorGenerico(Pratica(), Definizione);

        translator.Traduci(new TurnStarted(1, 30));
        translator.Traduci(Dispatch(ValutaConfrontiTool.Name));
        translator.Traduci(CompletamentoConfrontiBloccante());

        translator.Traduci(new TurnStarted(2, 30));
        translator.Traduci(Dispatch(ValutaCoerenzaTool.Name));
        translator.Traduci(CompletamentoGiudiceConReale(coerente: false));

        var uscita = translator.EmettiEsitoFinale();
        var (_, outcomeJson) = uscita.Single(e => e.Type == "outcome");
        var esito = JsonSerializer.Deserialize<OutcomeEvent>(outcomeJson, SseJson.Options)!;

        Assert.Equal("red", esito.Cls);
        Assert.Equal("Bloccato — disaccordo tra documenti", esito.Title);
        Assert.DoesNotContain("controllo non concluso", esito.Reason, StringComparison.OrdinalIgnoreCase);
        // Il giudice non è mai stato avviato per davvero (SuDispatch l'ha ignorato, pipeline già
        // bloccata) — nessuna segnalazione dal giudice, comportamento invariato.
        Assert.True(esito.Segnalazioni is null || esito.Segnalazioni.Count == 0);
    }
}
