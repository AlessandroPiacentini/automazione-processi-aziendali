using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// Punto 2: verifica diretta del bug
/// che la correzione elimina — <c>DateOnly.FromDateTime(DateTime.UtcNow)</c> darebbe la data civile
/// sbagliata nelle ore fra mezzanotte locale e mezzanotte UTC.
/// </summary>
public sealed class CalcolatoreDataIstruttoriaTests
{
    private sealed class OrarioFisso(DateTimeOffset istante) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => istante;
    }

    [Fact]
    public void Zero_e_trenta_del_primo_settembre_a_Roma_e_ancora_31_agosto_in_utc()
    {
        // 2026-09-01 00:30 CEST (UTC+2 in estate) = 2026-08-31 22:30 UTC.
        var istanteUtc = new DateTimeOffset(2026, 8, 31, 22, 30, 0, TimeSpan.Zero);
        var fuso = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

        var dataIstruttoria = CalcolatoreDataIstruttoria.Adesso(new OrarioFisso(istanteUtc), fuso);

        Assert.Equal(new DateOnly(2026, 9, 1), dataIstruttoria);
    }

    [Fact]
    public void Un_istante_di_mattina_utc_e_lo_stesso_giorno_in_entrambi_i_fusi()
    {
        var istanteUtc = new DateTimeOffset(2026, 8, 31, 10, 0, 0, TimeSpan.Zero);
        var fuso = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

        var dataIstruttoria = CalcolatoreDataIstruttoria.Adesso(new OrarioFisso(istanteUtc), fuso);

        Assert.Equal(new DateOnly(2026, 8, 31), dataIstruttoria);
    }
}
