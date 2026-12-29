using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Web.Billing;

/// <summary>Cosa contiene l'ordine: solo il corso, solo ore di consulenza, o tutti e due insieme.</summary>
public enum TipoOrdine { Corso, Consulenza, Misto, Rate, Saldo }

/// <summary>Cosa si vende con un link: un piano del corso, ore di consulenza o entrambi, con l'eventuale sconto in euro.</summary>
public record OrdineLink(TipoOrdine Tipo, Piano? Piano, decimal? Ore, long ScontoCentesimi, string? Email, string? Nota,
    int? Rate = null, long? RataCentesimi = null, long? AnticipoCentesimi = null, bool Progressivo = false);

/// <summary>Sezione "Consulenza" della configurazione. Il prezzo orario sta qui, mai nel link.</summary>
public class ConsulenzaOptions
{
    public const string Section = "Consulenza";

    public long PrezzoOraCentesimi { get; set; } = 19900;
    public string Valuta { get; set; } = "eur";
    public decimal OreMin { get; set; } = 0.5m;
    public decimal OreMax { get; set; } = 20m;
    public string Descrizione { get; set; } = "Consulenza con Alessandro Piacentini";
}

public record RiepilogoOrdine(long Listino, long Sconto, long Totale, string Valuta, string Descrizione, string? Errore, long Corso = 0, long Consulenza = 0, int Rate = 0, long Rata = 0, long Anticipo = 0)
{
    public bool Ok => Errore is null;
}

/// <summary>
/// Le regole di prezzo e sconto, in un posto solo: le usano l'anteprima del pannello, la creazione del pagamento e i test.
/// Lo sconto è in euro (valuta del prezzo), mai oltre il prezzo, e il totale non scende sotto il minimo di Stripe (0,50).
/// </summary>
public static class OrdineCalcolo
{
    public const long MinimoStripeCentesimi = 50;

    public const int RateMin = 2, RateMax = 24;

    public static RiepilogoOrdine Calcola(OrdineLink o, Listino? listino, ConsulenzaOptions cons)
    {
        if (o.Tipo == TipoOrdine.Rate) return CalcolaRate(o, listino);

        var conCorso = o.Tipo != TipoOrdine.Consulenza;
        var conOre = o.Tipo != TipoOrdine.Corso;
        long corsoCent = 0, oreCent = 0;
        string? valutaOrdine = null;
        var parti = new List<string>();
        if (conCorso)
        {
            if (o.Piano is not { } piano || !Enum.IsDefined(piano)) return Errore("Scegli un piano.", "eur");
            var prezzo = listino?.Prezzo(piano);
            if (prezzo is null) return Errore("Il prezzo del piano non è disponibile su Stripe: controlla i prezzi.", "eur");
            corsoCent = prezzo.Centesimi;
            valutaOrdine = prezzo.Valuta;
            parti.Add($"Italian AI Specialist: piano {piano}");
        }
        if (conOre)
        {
            if (o.Ore is not { } ore || ore < cons.OreMin || ore > cons.OreMax || ore * 2 != decimal.Truncate(ore * 2))
                return Errore($"Le ore di consulenza vanno da {Ore(cons.OreMin)} a {cons.OreMax:0} ore, a mezz'ore.", cons.Valuta);
            if (valutaOrdine is not null && !string.Equals(valutaOrdine, cons.Valuta, StringComparison.OrdinalIgnoreCase))
                return Errore("Il corso e la consulenza hanno valute diverse: non si possono pagare insieme.", valutaOrdine);
            oreCent = (long)decimal.Round(cons.PrezzoOraCentesimi * ore, 0, MidpointRounding.AwayFromZero);
            valutaOrdine = cons.Valuta;
            parti.Add($"{cons.Descrizione}: {Ore(ore)}");
        }
        var listinoCent = corsoCent + oreCent;
        var valuta = valutaOrdine ?? "eur";
        var descrizione = string.Join(" + ", parti);

        if (o.ScontoCentesimi < 0) return Errore("Lo sconto non può essere negativo.", valuta);
        if (o.ScontoCentesimi >= listinoCent && o.ScontoCentesimi > 0)
            return Errore($"Lo sconto ({Euro(o.ScontoCentesimi, valuta)}) deve essere inferiore al prezzo ({Euro(listinoCent, valuta)}).", valuta, listinoCent);
        var totale = listinoCent - o.ScontoCentesimi;
        if (totale < MinimoStripeCentesimi) return Errore("Il totale deve essere di almeno 0,50.", valuta, listinoCent);
        return new RiepilogoOrdine(listinoCent, o.ScontoCentesimi, totale, valuta, descrizione, null, corsoCent, oreCent);
    }

    /// <summary>Un piano pagato a rate mensili: l'importo di ogni rata lo sceglie chi crea il link, il totale è rata x numero di rate.</summary>
    private static RiepilogoOrdine CalcolaRate(OrdineLink o, Listino? listino)
    {
        if (o.Piano is not { } piano || !Enum.IsDefined(piano)) return Errore("Scegli il piano da pagare a rate.", "eur");
        if (o.Rate is not { } rate || rate < RateMin || rate > RateMax) return Errore($"Il numero di rate va da {RateMin} a {RateMax}.", "eur");
        if (o.RataCentesimi is not { } rata || rata < MinimoStripeCentesimi) return Errore("Scrivi l'importo di ogni rata (almeno 0,50).", "eur");
        var prezzo = listino?.Prezzo(piano);
        var valuta = prezzo?.Valuta ?? "eur";
        var anticipo = o.AnticipoCentesimi ?? 0;
        if (anticipo < 0 || (anticipo > 0 && anticipo < MinimoStripeCentesimi)) return Errore("L'anticipo deve essere di almeno 0,50, oppure lascialo vuoto.", valuta);
        var totale = anticipo + rata * rate;
        if (totale > 10_000_000) return Errore("Il totale delle rate è troppo alto: controlla l'importo.", valuta);
        return new RiepilogoOrdine(prezzo?.Centesimi ?? 0, 0, totale, valuta,
            $"Italian AI Specialist: piano {piano}, {rate} rate da {Euro(rata, valuta)}" + (anticipo > 0 ? $" con anticipo di {Euro(anticipo, valuta)}" : ""),
            null, totale, 0, rate, rata, anticipo);
    }

    private static RiepilogoOrdine Errore(string testo, string valuta, long listino = 0) => new(listino, 0, 0, valuta, "", testo);

    /// <summary>"1 ora", "1,5 ore", "2 ore".</summary>
    public static string Ore(decimal ore)
    {
        var t = ore.ToString("0.##", CultureInfo.GetCultureInfo("it-IT"));
        return ore == 1 ? "1 ora" : $"{t} ore";
    }

    /// <summary>"1.399 €" o "1.399,50 €".</summary>
    public static string Euro(long centesimi, string valuta = "eur")
        => Listino.Formatta(new PrezzoPiano(centesimi, valuta));

    /// <summary>Accetta "100", "100,50" e "100.50" (euro). Vuoto = 0. Null se non è un numero positivo.</summary>
    public static long? ParseEuro(string? testo)
    {
        if (string.IsNullOrWhiteSpace(testo)) return 0;
        var t = testo.Trim().Replace("€", "").Replace(" ", "");
        if (t.Contains(',') && t.Contains('.')) t = t.Replace(".", "");         // 1.234,50
        t = t.Replace(',', '.');
        if (!decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) || v < 0 || v > 100000) return null;
        return (long)decimal.Round(v * 100, 0, MidpointRounding.AwayFromZero);
    }

    public static decimal? ParseOre(string? testo)
    {
        if (string.IsNullOrWhiteSpace(testo)) return null;
        var t = testo.Trim().Replace(',', '.');
        return decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) ? v : null;
    }
}

/// <summary>
/// Link di vendita firmati: /ordine/&lt;codice&gt;. Dentro ci sono cosa si vende, lo sconto, l'email e la scadenza, firmati con una chiave
/// derivata da VIDEO_TOKEN_KEY (diversa da quella dei video: i due tipi di codice non si scambiano). Cambiare anche una cifra
/// del codice, per esempio lo sconto, lo rende non valido. Ogni apertura crea un pagamento Stripe nuovo (valido 24 ore).
/// </summary>
public class LinkFirmatoService
{
    private const string Etichetta = "ordine-link-v1";
    private readonly byte[] _chiave;
    private readonly TimeProvider _time;

    public LinkFirmatoService(IOptions<VideoTokenOptions> options, TimeProvider time)
    {
        var grezza = Encoding.UTF8.GetBytes(options.Value.Key);
        if (grezza.Length < 32) throw new InvalidOperationException("VIDEO_TOKEN_KEY deve essere lunga almeno 32 caratteri.");
        _chiave = HMACSHA256.HashData(grezza, Encoding.UTF8.GetBytes(Etichetta));
        _time = time;
    }

    private sealed class Dati
    {
        [JsonPropertyName("t")] public string T { get; set; } = "";
        [JsonPropertyName("p")] public string? P { get; set; }
        [JsonPropertyName("o")] public decimal? O { get; set; }
        [JsonPropertyName("s")] public long S { get; set; }
        [JsonPropertyName("e")] public string? E { get; set; }
        [JsonPropertyName("n")] public string? N { get; set; }
        [JsonPropertyName("x")] public long X { get; set; }
        [JsonPropertyName("r")] public int? R { get; set; }
        [JsonPropertyName("i")] public long? I { get; set; }
        [JsonPropertyName("a")] public long? A { get; set; }
        [JsonPropertyName("g")] public bool? G { get; set; }
    }

    public string Crea(OrdineLink o, TimeSpan validita)
    {
        var d = new Dati
        {
            T = o.Tipo switch { TipoOrdine.Consulenza => "c", TipoOrdine.Misto => "m", TipoOrdine.Rate => "r", TipoOrdine.Saldo => "s", _ => "k" },
            P = o.Piano?.ToString(), O = o.Ore, S = o.ScontoCentesimi, R = o.Rate, I = o.RataCentesimi, A = o.AnticipoCentesimi, G = o.Progressivo ? true : null,
            E = string.IsNullOrWhiteSpace(o.Email) ? null : o.Email.Trim(),
            N = string.IsNullOrWhiteSpace(o.Nota) ? null : (o.Nota.Trim().Length > 200 ? o.Nota.Trim()[..200] : o.Nota.Trim()),
            X = _time.GetUtcNow().Add(validita).ToUnixTimeSeconds(),
        };
        var payload = JsonSerializer.SerializeToUtf8Bytes(d);
        return B64(payload) + "." + B64(HMACSHA256.HashData(_chiave, payload));
    }

    /// <summary>L'ordine del link, oppure null se il codice è manomesso, scaduto o illeggibile.</summary>
    public OrdineLink? Verifica(string? codice)
    {
        if (string.IsNullOrEmpty(codice) || codice.Length > 1200) return null;
        var parti = codice.Split('.');
        if (parti.Length != 2) return null;
        byte[] payload, firma;
        try { payload = Da64(parti[0]); firma = Da64(parti[1]); }
        catch (FormatException) { return null; }
        if (!CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(_chiave, payload), firma)) return null;

        Dati? d;
        try { d = JsonSerializer.Deserialize<Dati>(payload); }
        catch (JsonException) { return null; }
        if (d is null || d.X < _time.GetUtcNow().ToUnixTimeSeconds()) return null;
        if (d.S < 0) return null;
        if (d.E is not null && !(d.E.Length <= 254 && MailAddress.TryCreate(d.E, out var m) && m.Address == d.E)) return null;
        if (d.N is { Length: > 200 }) return null;

        if (d.T == "r" && d.R is >= OrdineCalcolo.RateMin and <= OrdineCalcolo.RateMax && d.I is > 0 && d.S == 0 && (d.A is null or >= 0)
            && Enum.TryParse<Piano>(d.P, out var pianoR) && Enum.IsDefined(pianoR) && d.P == pianoR.ToString())
            return new OrdineLink(TipoOrdine.Rate, pianoR, null, 0, d.E, d.N, d.R, d.I, d.A, d.G == true);
        // saldo del residuo: nella nota c'è l'id dell'abbonamento Stripe; il residuo lo calcola il server dai dati veri
        if (d.T == "s" && d.N is { Length: > 4 } nSaldo && nSaldo.StartsWith("sub_", StringComparison.Ordinal) && d.S == 0
            && Enum.TryParse<Piano>(d.P, out var pianoS) && Enum.IsDefined(pianoS) && d.P == pianoS.ToString())
            return new OrdineLink(TipoOrdine.Saldo, pianoS, null, 0, d.E, d.N);
        if (d.T == "c") return new OrdineLink(TipoOrdine.Consulenza, null, d.O, d.S, d.E, d.N);
        if (d.T == "m" && d.O is not null && Enum.TryParse<Piano>(d.P, out var pianoM) && Enum.IsDefined(pianoM) && d.P == pianoM.ToString())
            return new OrdineLink(TipoOrdine.Misto, pianoM, d.O, d.S, d.E, d.N);
        if (d.T == "k" && Enum.TryParse<Piano>(d.P, out var piano) && Enum.IsDefined(piano) && d.P == piano.ToString())
            return new OrdineLink(TipoOrdine.Corso, piano, null, d.S, d.E, d.N);
        return null;
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static byte[] Da64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
