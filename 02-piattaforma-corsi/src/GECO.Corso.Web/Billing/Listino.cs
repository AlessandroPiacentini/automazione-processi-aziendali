using System.Globalization;
using GECO.Corso.Domain.Enums;

namespace GECO.Corso.Web.Billing;

public record PrezzoPiano(long Centesimi, string Valuta);

/// <summary>Prezzi dei tre piani letti da Stripe (stessa valuta). Serve alla vetrina e al calcolo della differenza per il passaggio di piano.</summary>
public class Listino(IReadOnlyDictionary<Piano, PrezzoPiano> prezzi)
{
    public PrezzoPiano? Prezzo(Piano p) => prezzi.TryGetValue(p, out var x) ? x : null;

    /// <summary>Quanto si paga passando da un piano a uno superiore: la differenza dei prezzi. Null se manca un prezzo o le valute non coincidono.</summary>
    public PrezzoPiano? Differenza(Piano da, Piano a)
    {
        if ((int)a <= (int)da) return null;
        var pa = Prezzo(a);
        var pd = Prezzo(da);
        if (pa is null || pd is null || !string.Equals(pa.Valuta, pd.Valuta, StringComparison.OrdinalIgnoreCase)) return null;
        var d = pa.Centesimi - pd.Centesimi;
        return d > 0 ? new PrezzoPiano(d, pa.Valuta) : null;
    }

    /// <summary>
    /// Il listino come lo vede chi sta pagando a rate: per lui il piano che ha adesso «vale» quanto ha già pagato.
    /// Così la differenza per passare a un piano superiore scala le rate già versate (prezzo del piano nuovo meno il pagato).
    /// </summary>
    public Listino ConCredito(Piano attuale, long pagatoCentesimi)
    {
        var p = Prezzo(attuale) ?? Prezzo(Piano.Base);
        var copia = prezzi.ToDictionary(x => x.Key, x => x.Value);
        copia[attuale] = new PrezzoPiano(pagatoCentesimi, p?.Valuta ?? "eur");
        return new Listino(copia);
    }

    /// <summary>"1.499 €" (euro) o "CHF 1.499": senza decimali se tondo.</summary>
    public static string Formatta(PrezzoPiano p)
    {
        var it = CultureInfo.GetCultureInfo("it-IT");
        var cifra = p.Centesimi % 100 == 0 ? (p.Centesimi / 100).ToString("N0", it) : (p.Centesimi / 100m).ToString("N2", it);
        return p.Valuta.Equals("eur", StringComparison.OrdinalIgnoreCase) ? $"{cifra} €" : $"{p.Valuta.ToUpperInvariant()} {cifra}";
    }
}

/// <summary>Nome del piano nell'indirizzo: /acquista/avanzato.</summary>
public static class PianoSlug
{
    public static bool TryParse(string? slug, out Piano piano)
    {
        piano = default;
        switch (slug?.Trim().ToLowerInvariant())
        {
            case "starter": piano = Piano.Starter; return true;
            case "base": piano = Piano.Base; return true;
            case "avanzato": piano = Piano.Avanzato; return true;
            case "pro": piano = Piano.Pro; return true;
            default: return false;
        }
    }

    public static string Of(Piano p) => p.ToString().ToLowerInvariant();
}
