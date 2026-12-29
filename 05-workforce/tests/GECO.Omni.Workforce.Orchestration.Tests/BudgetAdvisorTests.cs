using Xunit;
using static GECO.Omni.Workforce.Orchestration.Tests.Harness;

namespace GECO.Omni.Workforce.Orchestration.Tests;

public sealed class BudgetAdvisorTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact]
    public void Con_pochi_giorni_di_storia_non_si_consiglia_nulla()
    {
        var r = BudgetAdvisor.Recommend("ops.calendario", 300_000, [100_268, 80_000, 120_000]);

        Assert.Null(r.Recommended);
        Assert.Equal(3, r.DaysObserved);
        Assert.Contains("dati insufficienti", r.Verdict, StringComparison.Ordinal);
        Assert.Null(BudgetAdvisor.Recommend("x", 300_000, []).Recommended);
        Assert.Null(BudgetAdvisor.Recommend("x", 300_000, [0, 0, 0, 0, 0, 0]).Recommended); // i giorni senza consumo non contano
    }

    [Fact]
    public void Il_consigliato_e_il_95_percentile_per_uno_e_mezzo_arrotondato_ai_diecimila()
    {
        long[] days = [100_000, 110_000, 90_000, 105_000, 95_000, 100_000, 120_000];

        var r = BudgetAdvisor.Recommend("ops.calendario", 300_000, days);

        Assert.Equal(7, r.DaysObserved);
        Assert.Equal(117_000, r.P95);                 // interpolato fra 110.000 e 120.000
        Assert.Equal(180_000, r.Recommended);         // 117.000 × 1,5 = 175.500 → 180.000
        Assert.Equal("adeguato", r.Verdict);
    }

    [Fact]
    public void Un_budget_troppo_stretto_o_troppo_largo_si_dice()
    {
        long[] busy = [250_000, 260_000, 240_000, 255_000, 270_000, 250_000];
        Assert.Contains("troppo stretto", BudgetAdvisor.Recommend("a", 300_000, busy).Verdict, StringComparison.Ordinal);

        long[] light = [20_000, 25_000, 30_000, 22_000, 28_000, 24_000];
        var wide = BudgetAdvisor.Recommend("a", 2_000_000, light);
        Assert.Contains("troppo largo", wide.Verdict, StringComparison.Ordinal);
        Assert.Equal(50_000, wide.Recommended); // mai sotto il minimo
    }

    [Fact]
    public async Task La_storia_si_legge_dal_registro_reale_solo_i_giorni_con_consumo_in_ordine()
    {
        var agent = Cal;
        for (var day = 0; day < 6; day++)
            await _h.Budget.RecordAsync(agent, new TokenUsage(1000 * (day + 1), 500, 0, 0), T0.AddDays(day));
        await _h.Budget.RecordAsync(new AgentIdentity("ops.altro", "personale"), new TokenUsage(999_999, 0, 0, 0), T0);

        var history = await ((IBudgetHistory)_h.Budget).GetDailyHistoryAsync(agent, 30, T0.AddDays(5));

        Assert.Equal([1500, 2500, 3500, 4500, 5500, 6500], history); // solo ops.calendario, dal più vecchio
        Assert.Equal(2, (await ((IBudgetHistory)_h.Budget).GetDailyHistoryAsync(agent, 2, T0.AddDays(5))).Count); // la finestra limita
    }

    [Fact]
    public async Task Il_comando_budget_calibra_dice_la_verita_con_i_dati_che_ci_sono()
    {
        await _h.Budget.RecordAsync(Cal, new TokenUsage(100_000, 268, 0, 0), T0);
        _h.NewGateway();

        var text = (await _h.Commands.HandleAsync("/budget calibra")).Text;

        Assert.Contains("ops.calendario", text, StringComparison.Ordinal);
        Assert.Contains("dati insufficienti", text, StringComparison.Ordinal);
        Assert.Contains("I budget li cambi tu", text, StringComparison.Ordinal);
    }
}
