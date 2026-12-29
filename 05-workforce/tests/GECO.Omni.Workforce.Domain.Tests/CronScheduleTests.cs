using GECO.Omni.Workforce.Domain;
using Xunit;

namespace GECO.Omni.Workforce.Domain.Tests;

public sealed class CronScheduleTests
{
    private static readonly TimeZoneInfo Zurich = TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich");

    private static DateTimeOffset Local(int y, int mo, int d, int h, int mi) => new(TimeZoneInfo.ConvertTimeToUtc(new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Unspecified), Zurich), TimeSpan.Zero);

    [Theory]
    [InlineData("0 7 * * *", 2026, 11, 17, 7, 0, true)]
    [InlineData("0 7 * * *", 2026, 11, 17, 7, 1, false)]
    [InlineData("*/15 * * * *", 2026, 11, 17, 10, 45, true)]
    [InlineData("*/15 * * * *", 2026, 11, 17, 10, 46, false)]
    [InlineData("30 8-18/2 * * 1-5", 2026, 11, 17, 10, 30, true)]   // martedì 10:30
    [InlineData("30 8-18/2 * * 1-5", 2026, 11, 17, 11, 30, false)]  // ora dispari
    [InlineData("30 8-18/2 * * 1-5", 2026, 11, 15, 10, 30, false)]  // domenica
    [InlineData("0 9 * * 0", 2026, 11, 15, 9, 0, true)]             // domenica = 0
    [InlineData("0 9 * * 7", 2026, 11, 15, 9, 0, true)]             // domenica = 7
    [InlineData("0 9 1,15 * *", 2026, 11, 15, 9, 0, true)]
    [InlineData("0 9 1,15 * *", 2026, 11, 16, 9, 0, false)]
    [InlineData("0 9 13 * 5", 2026, 11, 13, 9, 0, true)]            // giorno 13 O venerdì (come cron): il 13/11/2026 è venerdì
    [InlineData("0 9 13 * 5", 2026, 11, 20, 9, 0, true)]            // venerdì
    [InlineData("0 9 13 * 5", 2026, 11, 18, 9, 0, false)]
    [InlineData("0 0 29 2 *", 2028, 2, 29, 0, 0, true)]
    [InlineData("5/20 * * * *", 2026, 11, 17, 10, 25, true)]         // da 5 in poi ogni 20
    [InlineData("5/20 * * * *", 2026, 11, 17, 10, 45, true)]
    [InlineData("5/20 * * * *", 2026, 11, 17, 10, 30, false)]
    public void L_orario_corrisponde_come_in_cron(string expression, int y, int mo, int d, int h, int mi, bool expected) =>
        Assert.Equal(expected, CronSchedule.Parse(expression).Matches(new DateTime(y, mo, d, h, mi, 0)));

    [Theory]
    [InlineData("")]
    [InlineData("0 7 * *")]
    [InlineData("0 7 * * * *")]
    [InlineData("60 7 * * *")]
    [InlineData("0 24 * * *")]
    [InlineData("0 7 32 * *")]
    [InlineData("0 7 * 13 *")]
    [InlineData("0 7 * * 8")]
    [InlineData("a b c d e")]
    [InlineData("*/0 * * * *")]
    [InlineData("5-1 * * * *")]
    [InlineData("0 7 -1 * *")]
    public void Un_orario_non_valido_e_un_errore_non_un_trigger_che_non_scatta(string expression)
    {
        Assert.Throws<FormatException>(() => CronSchedule.Parse(expression));
        Assert.False(CronSchedule.TryParse(expression, out _));
    }

    [Fact]
    public void Le_occorrenze_in_una_finestra_sono_nel_fuso_del_CEO_e_in_ordine()
    {
        var schedule = CronSchedule.Parse("0 7 * * *");
        var found = schedule.Occurrences(Local(2026, 11, 17, 6, 0), Local(2026, 11, 19, 8, 0), Zurich);

        Assert.Equal([Local(2026, 11, 17, 7, 0), Local(2026, 11, 18, 7, 0), Local(2026, 11, 19, 7, 0)], found);
        Assert.Empty(schedule.Occurrences(Local(2026, 11, 17, 7, 0), Local(2026, 11, 17, 7, 0), Zurich)); // l'estremo iniziale è escluso
        Assert.Single(schedule.Occurrences(Local(2026, 11, 17, 6, 59), Local(2026, 11, 17, 7, 0), Zurich)); // quello finale incluso
    }

    [Fact]
    public void Nel_cambio_d_ora_un_orario_inesistente_non_scatta_e_uno_doppio_scatta_una_volta_sola()
    {
        var zurich = Zurich;
        // 2026-03-29: alle 02:00 le lancette vanno a 03:00 (le 02:30 non esistono)
        var spring = CronSchedule.Parse("30 2 * * *").Occurrences(new DateTimeOffset(2026, 3, 28, 12, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 3, 30, 12, 0, 0, TimeSpan.Zero), zurich);
        Assert.Single(spring); // il 28 e il 30 sì, il 29 no
        // 2026-10-25: alle 03:00 le lancette tornano alle 02:00 (le 02:30 esistono due volte)
        var autumn = CronSchedule.Parse("30 2 * * *").Occurrences(new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 10, 26, 12, 0, 0, TimeSpan.Zero), zurich);
        Assert.Equal(3, autumn.Count); // 25/10 una volta sola
    }
}
