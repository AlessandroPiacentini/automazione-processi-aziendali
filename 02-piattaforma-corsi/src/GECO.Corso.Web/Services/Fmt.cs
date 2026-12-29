namespace GECO.Corso.Web.Services;

public static class Fmt
{
    /// <summary>SQLite perde il DateTimeKind: le date nel database sono sempre UTC.</summary>
    public static string Data(DateTime? d)
        => d is null ? "—" : DateTime.SpecifyKind(d.Value, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy HH:mm");

    public static string Giorno(DateTime? d)
        => d is null ? "—" : DateTime.SpecifyKind(d.Value, DateTimeKind.Utc).ToLocalTime().ToString("dd/MM/yyyy");

    public static string Minuti(int secondi) => $"{secondi / 60}:{secondi % 60:00}";
}
