using System.Globalization;

namespace GECO.Omni.Workforce.Domain;

/// <summary>
/// Un orario ricorrente nel formato cron a 5 campi (<c>minuto ora giorno-del-mese mese giorno-della-settimana</c>), valutato nel fuso del CEO. Supporta <c>*</c>, elenchi (<c>1,15</c>),
/// intervalli (<c>1-5</c>), passi (<c>*/15</c>, <c>8-18/2</c>) e i giorni della settimana 0-7 (0 e 7 = domenica). Come in cron, se giorno-del-mese e giorno-della-settimana sono
/// entrambi limitati basta che ne valga uno. Un'espressione non valida è un errore all'avvio, mai un trigger che non scatta in silenzio.
/// </summary>
public sealed class CronSchedule
{
    private readonly bool[] _minutes = new bool[60];
    private readonly bool[] _hours = new bool[24];
    private readonly bool[] _days = new bool[32];
    private readonly bool[] _months = new bool[13];
    private readonly bool[] _weekdays = new bool[7];
    private readonly bool _daysRestricted;
    private readonly bool _weekdaysRestricted;

    private CronSchedule(string expression, bool daysRestricted, bool weekdaysRestricted)
    {
        Expression = expression;
        _daysRestricted = daysRestricted;
        _weekdaysRestricted = weekdaysRestricted;
    }

    /// <summary>L'espressione originale.</summary>
    public string Expression { get; }

    /// <summary>Legge un'espressione.</summary>
    /// <exception cref="FormatException">L'espressione non è valida.</exception>
    public static CronSchedule Parse(string expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        var parts = expression.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5)
            throw new FormatException($"Orario cron non valido '{expression}': servono 5 campi (minuto ora giorno mese giorno-settimana).");

        var schedule = new CronSchedule(string.Join(' ', parts), parts[2] != "*", parts[4] != "*");
        Fill(parts[0], 0, 59, schedule._minutes, "minuto");
        Fill(parts[1], 0, 23, schedule._hours, "ora");
        Fill(parts[2], 1, 31, schedule._days, "giorno del mese");
        Fill(parts[3], 1, 12, schedule._months, "mese");
        var weekdays = new bool[8];
        Fill(parts[4], 0, 7, weekdays, "giorno della settimana");
        for (var i = 0; i < 7; i++)
            schedule._weekdays[i] = weekdays[i] || (i == 0 && weekdays[7]);
        return schedule;
    }

    /// <summary>Vero se l'espressione è valida.</summary>
    public static bool TryParse(string expression, out CronSchedule? schedule)
    {
        try
        {
            schedule = Parse(expression);
            return true;
        }
        catch (FormatException)
        {
            schedule = null;
            return false;
        }
    }

    /// <summary>Vero se l'orario locale (al minuto) è uno di quelli previsti.</summary>
    public bool Matches(DateTime local)
    {
        if (!_minutes[local.Minute] || !_hours[local.Hour] || !_months[local.Month])
            return false;
        var dayOk = _days[local.Day];
        var weekdayOk = _weekdays[(int)local.DayOfWeek];
        return _daysRestricted && _weekdaysRestricted ? dayOk || weekdayOk : dayOk && weekdayOk;
    }

    /// <summary>
    /// Gli istanti previsti nell'intervallo <c>(after, upTo]</c> nel fuso indicato, in ordine, come UTC. Un orario che nel cambio d'ora non esiste (salto primaverile) non scatta;
    /// uno che esiste due volte (ritorno all'ora solare) scatta una volta sola.
    /// </summary>
    public IReadOnlyList<DateTimeOffset> Occurrences(DateTimeOffset after, DateTimeOffset upTo, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var result = new List<DateTimeOffset>();
        if (upTo <= after)
            return result;
        // Si scorre il tempo UTC a passi di un minuto: semplice, corretto nei cambi d'ora, e le finestre sono di ore.
        var cursor = new DateTimeOffset(after.UtcDateTime.Year, after.UtcDateTime.Month, after.UtcDateTime.Day, after.UtcDateTime.Hour, after.UtcDateTime.Minute, 0, TimeSpan.Zero).AddMinutes(1);
        var lastLocal = DateTime.MinValue;
        for (; cursor <= upTo; cursor = cursor.AddMinutes(1))
        {
            var local = TimeZoneInfo.ConvertTime(cursor, zone).DateTime;
            if (local == lastLocal)
                continue; // ritorno all'ora solare: la stessa ora locale due volte, si conta la prima
            lastLocal = local;
            if (Matches(local))
                result.Add(cursor);
        }
        return result;
    }

    private static void Fill(string field, int min, int max, bool[] target, string name)
    {
        foreach (var item in field.Split(','))
        {
            var (range, step) = SplitStep(item, name);
            int from, to;
            if (range == "*")
            {
                (from, to) = (min, max);
            }
            else if (range.Contains('-', StringComparison.Ordinal))
            {
                var ends = range.Split('-');
                if (ends.Length != 2)
                    throw new FormatException($"Campo {name} non valido: '{item}'.");
                (from, to) = (Number(ends[0], name), Number(ends[1], name));
            }
            else
            {
                from = Number(range, name);
                to = step > 1 ? max : from; // «5/10» = da 5 in poi ogni 10
            }

            if (from < min || to > max || from > to)
                throw new FormatException($"Campo {name} fuori dall'intervallo {min}-{max}: '{item}'.");
            for (var v = from; v <= to; v += step)
                target[v] = true;
        }
    }

    private static (string Range, int Step) SplitStep(string item, string name)
    {
        var slash = item.Split('/');
        if (slash.Length == 1)
            return (item, 1);
        if (slash.Length != 2 || !int.TryParse(slash[1], NumberStyles.None, CultureInfo.InvariantCulture, out var step) || step < 1)
            throw new FormatException($"Passo non valido nel campo {name}: '{item}'.");
        return (slash[0], step);
    }

    private static int Number(string text, string name) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw new FormatException($"Valore non valido nel campo {name}: '{text}'.");
}
