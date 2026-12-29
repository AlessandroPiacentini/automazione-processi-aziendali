using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace GECO.Omni.Istruttoria;

/// <summary>Esito di un controllo formale deterministico (spec §3.2, sezione <c>validatori</c>).</summary>
public sealed record EsitoValidatoreFormale(bool Valido, string? Motivo);

/// <summary>
/// Controlli formali deterministici (checksum reali, non solo forma) — sostituisce la parte
/// riusabile di <c>FieldFormatValidator</c> (Cqs.Core): codice fiscale, IBAN, partita IVA. Zero
/// dipendenze da LLM/rete, stesso principio del cablato: «un campo che non supera la validazione è a
/// bassa confidence a prescindere da cosa dice l'LLM» — qui espone solo il controllo, la decisione su
/// cosa farne (abbassare confidence, sospendere) è a carico del chiamante (Fase 4, Istruttoria.Tools).
/// </summary>
public static partial class ValidatoriFormali
{
    [GeneratedRegex("^[A-Z]{6}[0-9]{2}[A-EHLMPRST][0-9]{2}[A-Z][0-9]{3}[A-Z]$")]
    private static partial Regex PatternCodiceFiscale();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spazi();

    [GeneratedRegex("^[A-Z]{2}[0-9]{2}[A-Z0-9]+$")]
    private static partial Regex PatternIban();

    [GeneratedRegex(@"^\d{11}$")]
    private static partial Regex PatternPartitaIva();

    private static readonly Dictionary<char, int> TabellaDispariCf = new()
    {
        ['0'] = 1, ['1'] = 0, ['2'] = 5, ['3'] = 7, ['4'] = 9, ['5'] = 13, ['6'] = 15, ['7'] = 17, ['8'] = 19, ['9'] = 21,
        ['A'] = 1, ['B'] = 0, ['C'] = 5, ['D'] = 7, ['E'] = 9, ['F'] = 13, ['G'] = 15, ['H'] = 17, ['I'] = 19, ['J'] = 21,
        ['K'] = 2, ['L'] = 4, ['M'] = 18, ['N'] = 20, ['O'] = 11, ['P'] = 3, ['Q'] = 6, ['R'] = 8, ['S'] = 12, ['T'] = 14,
        ['U'] = 16, ['V'] = 10, ['W'] = 22, ['X'] = 25, ['Y'] = 24, ['Z'] = 23,
    };

    /// <summary>
    /// Applica il controllo corrispondente a <paramref name="tipo"/> (<see cref="TipoValidatoreValori"/>).
    /// Tappa 1.3: prima un tipo sconosciuto restituiva
    /// "ogni valore è formalmente valido" — il difetto di classe di questa tappa (un controllo che non
    /// parte e non lo dice è peggio di un controllo che manca). V27 (DefinizioneValidator) impedisce
    /// già questo caso al caricamento; questo throw è la difesa in profondità.
    /// </summary>
    public static EsitoValidatoreFormale Valida(string tipo, string valore) => tipo switch
    {
        TipoValidatoreValori.CodiceFiscaleIt => ValidaCodiceFiscale(valore),
        TipoValidatoreValori.Iban => ValidaIban(valore),
        TipoValidatoreValori.PartitaIvaIt => ValidaPartitaIva(valore),
        _ => throw new InvalidOperationException($"Tipo di validatore formale sconosciuto: '{tipo}'."),
    };

    /// <summary>Codice fiscale italiano: formato a 16 caratteri + carattere di controllo reale (algoritmo ufficiale pari/dispari).</summary>
    public static EsitoValidatoreFormale ValidaCodiceFiscale(string valoreGrezzo)
    {
        var cf = valoreGrezzo.Trim().ToUpperInvariant();
        if (cf.Length != 16 || !PatternCodiceFiscale().IsMatch(cf))
            return new EsitoValidatoreFormale(false, "formato codice fiscale non riconosciuto (16 caratteri attesi)");

        var atteso = CarattereControlloCf(cf.AsSpan(0, 15));
        return atteso == cf[15]
            ? new EsitoValidatoreFormale(true, null)
            : new EsitoValidatoreFormale(false, $"carattere di controllo errato (atteso '{atteso}')");
    }

    /// <summary>IBAN: struttura + checksum reale ISO 7064 MOD 97-10.</summary>
    public static EsitoValidatoreFormale ValidaIban(string valoreGrezzo)
    {
        var iban = Spazi().Replace(valoreGrezzo, "").ToUpperInvariant();
        if (iban.Length is < 15 or > 34 || !PatternIban().IsMatch(iban))
            return new EsitoValidatoreFormale(false, "formato IBAN non riconosciuto");

        var riarrangiato = iban[4..] + iban[..4];
        var numerico = new StringBuilder(riarrangiato.Length * 2);
        foreach (var ch in riarrangiato)
            numerico.Append(char.IsDigit(ch) ? ch.ToString() : (ch - 'A' + 10).ToString(CultureInfo.InvariantCulture));

        var resto = BigInteger.Parse(numerico.ToString(), CultureInfo.InvariantCulture) % 97;
        return resto == 1
            ? new EsitoValidatoreFormale(true, null)
            : new EsitoValidatoreFormale(false, "checksum IBAN (ISO 7064 MOD 97-10) non valido");
    }

    /// <summary>Partita IVA italiana: 11 cifre + carattere di controllo (algoritmo Luhn-like ufficiale).</summary>
    public static EsitoValidatoreFormale ValidaPartitaIva(string valoreGrezzo)
    {
        var piva = Spazi().Replace(valoreGrezzo, "");
        if (!PatternPartitaIva().IsMatch(piva))
            return new EsitoValidatoreFormale(false, "formato partita IVA non riconosciuto (11 cifre attese)");

        var somma = 0;
        for (var i = 0; i < 10; i++)
        {
            var cifra = piva[i] - '0';
            if (i % 2 == 0)
            {
                somma += cifra;
            }
            else
            {
                var doppio = cifra * 2;
                somma += doppio > 9 ? doppio - 9 : doppio;
            }
        }

        var atteso = (10 - somma % 10) % 10;
        var effettivo = piva[10] - '0';
        return atteso == effettivo
            ? new EsitoValidatoreFormale(true, null)
            : new EsitoValidatoreFormale(false, $"carattere di controllo errato (atteso '{atteso}')");
    }

    private static char CarattereControlloCf(ReadOnlySpan<char> primi15)
    {
        var somma = 0;
        for (var i = 0; i < primi15.Length; i++)
        {
            var posizione = i + 1;
            somma += posizione % 2 == 1 ? TabellaDispariCf[primi15[i]] : ValorePariCf(primi15[i]);
        }
        return (char)('A' + somma % 26);
    }

    private static int ValorePariCf(char c) => char.IsDigit(c) ? c - '0' : c - 'A';
}
