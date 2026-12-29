namespace GECO.CRM.Web.Components.Ui;

/// <summary>Timestamp relativi ("2 h fa") con assoluto per il tooltip.</summary>
public static class RelativeTime
{
    public static string Format(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span < TimeSpan.Zero)
        {
            span = TimeSpan.Zero;
        }

        if (span < TimeSpan.FromMinutes(1))
        {
            return "ora";
        }
        if (span < TimeSpan.FromHours(1))
        {
            return $"{(int)span.TotalMinutes} min fa";
        }
        if (span < TimeSpan.FromDays(1))
        {
            return $"{(int)span.TotalHours} h fa";
        }
        if (span < TimeSpan.FromDays(30))
        {
            return $"{(int)span.TotalDays} g fa";
        }
        if (span < TimeSpan.FromDays(365))
        {
            return $"{(int)(span.TotalDays / 30)} mesi fa";
        }
        return $"{(int)(span.TotalDays / 365)} anni fa";
    }

    public static string Absolute(DateTime utc) => utc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
}
