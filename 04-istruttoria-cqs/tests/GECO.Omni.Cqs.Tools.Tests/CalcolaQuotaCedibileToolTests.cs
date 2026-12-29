using GECO.Omni.Abstractions;
using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Tools.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GECO.Omni.Cqs.Tools.Tests;

public class CalcolaQuotaCedibileToolTests
{
    private static AiToolCall ToolCall(string argumentsJson) => new()
    {
        FunctionName = CalcolaQuotaCedibileTool.Name,
        CallId = "call-1",
        ArgumentsJson = argumentsJson,
    };

    [Fact]
    public async Task Calcolo_riuscito_usa_la_platea_della_pratica_non_un_argomento_llm()
    {
        // Gli argomenti LLM non hanno nemmeno una proprietà "platea": è strutturalmente impossibile
        // spoofarla. Qui verifichiamo che la platea usata nel calcolo sia quella della pratica salvata
        // (PensionatoInps), anche se non compare da nessuna parte nel JSON degli argomenti.
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.PensionatoInps, []));

        var esitoFisso = new QuotaCedibileResult(320m, 7680m, 0m, 320m, false, null, [], []);
        var calculator = new FakeQuotaCedibileCalculator(esitoFisso);

        var tool = new CalcolaQuotaCedibileTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<CalcolaQuotaCedibileTool>.Instance,
            praticaStore, calculator);

        var risultato = await tool.ExecuteAsync(ToolCall(
            """{"pratica_id":"pratica-1","netto_mensile":1600,"durata_mesi":24,"tasso_annuo_nominale":0.08,"tfr_maturato":0,"cessioni_o_deleghe_in_corso":0}"""));

        Assert.NotEqual(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
        Assert.Equal(Platea.PensionatoInps, calculator.UltimaRichiesta?.Platea);
        Assert.Contains("\"quota_residua\":320", risultato.OutputJson);
    }

    [Fact]
    public async Task Calcolo_riuscito_registra_la_quota_residua_nell_audit_trail()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.PensionatoInps, []));

        var esitoFisso = new QuotaCedibileResult(320m, 7680m, 0m, 320m, false, null, [], []);
        var calculator = new FakeQuotaCedibileCalculator(esitoFisso);
        var auditTrail = new FakeCqsAuditTrail();

        var tool = new CalcolaQuotaCedibileTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<CalcolaQuotaCedibileTool>.Instance,
            praticaStore, calculator, auditTrail);

        await tool.ExecuteAsync(ToolCall(
            """{"pratica_id":"pratica-1","netto_mensile":1600,"durata_mesi":24,"tasso_annuo_nominale":0.08,"tfr_maturato":0,"cessioni_o_deleghe_in_corso":0}"""));

        var chiamata = Assert.Single(auditTrail.ChiamateTool);
        Assert.Equal("pratica-1", chiamata.PraticaId);
        Assert.Contains("320", chiamata.Esito);
    }

    [Fact]
    public async Task Errore_di_dominio_del_calcolatore_diventa_esito_bloccato()
    {
        var praticaStore = new FakePraticaStore();
        praticaStore.Seed(new Pratica("pratica-1", "tenant-1", Platea.DipendentePrivato, []));

        var calculator = new ThrowingQuotaCedibileCalculator();
        var tool = new CalcolaQuotaCedibileTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<CalcolaQuotaCedibileTool>.Instance,
            praticaStore, calculator);

        var risultato = await tool.ExecuteAsync(ToolCall(
            """{"pratica_id":"pratica-1","netto_mensile":1600,"durata_mesi":121,"tasso_annuo_nominale":0.08,"tfr_maturato":0,"cessioni_o_deleghe_in_corso":0}"""));

        Assert.Equal(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
    }

    [Fact]
    public async Task Pratica_inesistente_restituisce_errore()
    {
        var tool = new CalcolaQuotaCedibileTool(
            new FakeAgenticContextProvider("tenant-1"), NullLogger<CalcolaQuotaCedibileTool>.Instance,
            new FakePraticaStore(), new FakeQuotaCedibileCalculator(new QuotaCedibileResult(0, 0, 0, 0, false, null, [], [])));

        var risultato = await tool.ExecuteAsync(ToolCall(
            """{"pratica_id":"non-esiste","netto_mensile":1600,"durata_mesi":24,"tasso_annuo_nominale":0.08,"tfr_maturato":0,"cessioni_o_deleghe_in_corso":0}"""));

        Assert.Equal(ToolCallValidationStatus.Blocked, risultato.LogEntry.ValidationStatus);
    }

    private sealed class ThrowingQuotaCedibileCalculator : IQuotaCedibileCalculator
    {
        public QuotaCedibileResult Calcola(QuotaCedibileRequest request) =>
            throw new CqsDomainException("La durata del piano deve essere compresa tra 1 e 120 mesi.");
    }
}
