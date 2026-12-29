namespace GECO.Omni.App.IstruttoriaDemoWeb.Demo;

/// <summary>
/// Punto 2: la data di istruttoria è
/// un fatto civile (italiano di default, configurabile — <see cref="DemoOptions.FusoOrarioIstruttoria"/>),
/// non un istante UTC. <c>DateOnly.FromDateTime(DateTime.UtcNow)</c> sbaglierebbe in silenzio nelle ore
/// fra mezzanotte locale e mezzanotte UTC — esattamente la classe di difetto ("due nozioni della stessa
/// cosa nel motore") che questo lavoro sta eliminando altrove (Punto 0, `ComparatoreValori`).
/// <see cref="TimeProvider"/> resta il seam per i test — mai <c>DateTime.Now</c> diretto.
/// </summary>
internal static class CalcolatoreDataIstruttoria
{
    public static DateOnly Adesso(TimeProvider timeProvider, TimeZoneInfo fuso)
    {
        var oraLocale = TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), fuso);
        return DateOnly.FromDateTime(oraLocale.DateTime);
    }
}
