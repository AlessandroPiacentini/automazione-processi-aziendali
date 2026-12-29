using System.Text.Json;
using GECO.Omni.Abstractions;
using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Tools;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// Punto Policy Cliente, `validatori[].gravita` —
/// prova diretta, eseguita dal vivo (zero LLM: JSON sintetico che imita esattamente l'output reale di
/// <c>estrai_documento</c>), che <c>LiveTranslatorGenerico.SuEstraiDocumentoCompletato</c> instrada
/// correttamente sui tre esiti prodotti da <c>TrattamentoValidatoreFormale</c> (Istruttoria.Core):
/// <c>Stato: FormatoNonValido</c> ferma la pipeline, <c>Stato: DaVerificare</c> segnala,
/// <c>Stato: Presente</c> + <c>GravitaValidatore: "informativa"</c> informa — mai un blocco per
/// attenzione/informativa, mai un silenzio per bloccante/attenzione. <b>F2.2 (22/09):</b> instradamento
/// su <c>Stato</c>/<c>GravitaValidatore</c> tipizzati, non più sul prefisso testuale di <c>Nota</c> (che
/// resta com'era, solo testo per l'operatore — non è più letta dal codice di decisione).
/// </summary>
public sealed class LiveTranslatorGenericoValidatoriTests
{
    private static readonly DefinizioneFascicolo Definizione = new(
        1, "test", "Test", "", [],
        [new DocumentoDefinito("doc-a", "Documento A", "doc", new Riconoscimento(["doc-a"], null), [])],
        new Checklist([], new Dictionary<string, IReadOnlyList<string>>()), null, [], [], [],
        new AmlConfig(false, null), [], [], [new PipelineNodo("estrazione", "Estrazione", CapacitaValori.Estrazione, null)],
        new GiudiceConfig(null, false), new StimaManuale(0, ""));

    private static PraticaGenerica Pratica() =>
        new("p1", "tenant-1", "test", "privato", [new DocumentoGenerico("doc-a", "doc-a", "a.pdf", "pdf", [])], new DateOnly(2026, 8, 31));

    private static ToolCallCompleted EventoEstrazione(string nome, string valore, double confidence, string? nota, StatoCampo stato = StatoCampo.Presente, string? gravitaValidatore = null)
    {
        var outputJson = JsonSerializer.Serialize(new
        {
            documento_id = "doc-a",
            campi = new[] { new { Nome = nome, Valore = valore, Confidence = confidence, Nota = nota, Stato = stato.ToString(), GravitaValidatore = gravitaValidatore } },
        });
        var logEntry = new ToolCallLogEntry("istruttoria", "p1", ToolCallValidationStatus.Allowed, null, 1, 1, null, null, ToolName: EstraiDocumentoTool.Name);
        return new ToolCallCompleted(EstraiDocumentoTool.Name, new ToolDispatchResult("call-1", outputJson, logEntry));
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
    public void Stato_FormatoNonValido_ferma_la_pipeline()
    {
        var esito = EsitoDopo(EventoEstrazione("CodiceFiscale", "X", 0d, "BLOCCANTE — formato non valido.", StatoCampo.FormatoNonValido, "bloccante"));

        Assert.Equal("red", esito.Cls);
        Assert.Contains("formato campo non valido", esito.Title, StringComparison.OrdinalIgnoreCase);
    }

    // Nota: in questo harness minimale (un solo nodo pipeline dichiarato) Cls risulta comunque "red"
    // per un motivo indipendente da questo test — P1: capacità
    // dichiarate ma mai concluse (confronti/calcoli, qui mai esercitate di proposito) producono "Errore
    // — controllo non concluso". Corretto e atteso: qui si verifica SOLO il contenuto di
    // Segnalazioni/Informazioni, non Cls (già coperto, per il caso bloccante, dal primo test sopra, dove
    // "Bloccato — formato campo non valido" vince comunque su "non concluso" — verificato).

    [Fact]
    public void Stato_DaVerificare_segnala_senza_bloccare_il_formato()
    {
        var esito = EsitoDopo(EventoEstrazione("CodiceFiscale", "X", 0.2, "Da verificare: formato non valido.", StatoCampo.DaVerificare, "attenzione"));

        Assert.NotEqual("Bloccato — formato campo non valido", esito.Title);
        Assert.NotNull(esito.Segnalazioni);
        Assert.Contains(esito.Segnalazioni!, e => e.V.Contains("Da verificare", StringComparison.OrdinalIgnoreCase));
        Assert.True(esito.Informazioni is null || !esito.Informazioni.Any(e => e.V.Contains("Da verificare", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void GravitaValidatore_informativa_informa_senza_bloccare_e_senza_segnalare()
    {
        var esito = EsitoDopo(EventoEstrazione("CodiceFiscale", "X", 0.9, "Nota: formato non valido.", StatoCampo.Presente, "informativa"));

        Assert.NotEqual("Bloccato — formato campo non valido", esito.Title);
        Assert.True(esito.Segnalazioni is null || esito.Segnalazioni.Count == 0);
        Assert.NotNull(esito.Informazioni);
        Assert.Contains(esito.Informazioni!, e => e.V.Contains("Nota:", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Nessuna_nota_non_produce_segnalazione_ne_informazione_ne_blocco_di_formato()
    {
        var esito = EsitoDopo(EventoEstrazione("CodiceFiscale", "RSSMRA80A01H501U", 0.95, null));

        Assert.NotEqual("Bloccato — formato campo non valido", esito.Title);
        Assert.True(esito.Segnalazioni is null || esito.Segnalazioni.Count == 0);
        Assert.True(esito.Informazioni is null || esito.Informazioni.Count == 0);
    }
}
