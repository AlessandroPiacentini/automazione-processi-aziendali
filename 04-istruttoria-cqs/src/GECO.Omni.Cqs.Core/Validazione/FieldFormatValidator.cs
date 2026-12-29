using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using GECO.Omni.Cqs;

namespace GECO.Omni.Cqs.Core.Validazione;

/// <summary>Esito di una regola di validazione di formato (G3/G4, §4.3 del piano di readiness).</summary>
/// <param name="Valido">Esito della regola.</param>
/// <param name="Motivo">Spiegazione leggibile, riportata in <see cref="CampoEstratto.Nota"/> quando <see cref="Valido"/> è <c>false</c>.</param>
public readonly record struct ValidazioneCampo(bool Valido, string? Motivo);

/// <summary>
/// Validazione deterministica di formato per campo, indipendente dalla confidence auto-dichiarata
/// dall'LLM: «un campo
/// che non supera la validazione è a bassa confidence a prescindere da cosa dice l'LLM». Zero
/// dipendenze da LLM/rete: solo aritmetica e parsing.
/// </summary>
public static class FieldFormatValidator
{
    private static readonly Regex PatternCf = new(
        "^[A-Z]{6}[0-9]{2}[A-EHLMPRST][0-9]{2}[A-Z][0-9]{3}[A-Z]$", RegexOptions.Compiled);

    private static readonly Dictionary<char, int> TabellaDispari = new()
    {
        ['0'] = 1, ['1'] = 0, ['2'] = 5, ['3'] = 7, ['4'] = 9, ['5'] = 13, ['6'] = 15, ['7'] = 17, ['8'] = 19, ['9'] = 21,
        ['A'] = 1, ['B'] = 0, ['C'] = 5, ['D'] = 7, ['E'] = 9, ['F'] = 13, ['G'] = 15, ['H'] = 17, ['I'] = 19, ['J'] = 21,
        ['K'] = 2, ['L'] = 4, ['M'] = 18, ['N'] = 20, ['O'] = 11, ['P'] = 3, ['Q'] = 6, ['R'] = 8, ['S'] = 12, ['T'] = 14,
        ['U'] = 16, ['V'] = 10, ['W'] = 22, ['X'] = 25, ['Y'] = 24, ['Z'] = 23,
    };

    private const decimal ImportoMassimoPlausibile = 10_000_000m;
    private const int AnnoMinimoPlausibile = 1900;
    private const int AnnoMassimoPlausibile = 2100;

    // Formati espliciti, non DateTime.TryParse con CultureInfo.InvariantCulture: quella cultura usa
    // il pattern breve US (MM/dd/yyyy), quindi "10/05/1983" verrebbe letto come 5 ottobre invece che
    // 10 maggio — un bug reale trovato con un caso della galleria (§4.3/R4: la coerenza anagrafica
    // segnalava un'incoerenza falsa perché il giorno/mese erano scambiati, non perché i dati lo fossero).
    private static readonly string[] FormatiData = ["yyyy-MM-dd", "dd/MM/yyyy", "dd-MM-yyyy", "d/M/yyyy", "d-M-yyyy"];

    private static bool TryParseDataItaliana(string valore, out DateTime data) =>
        DateTime.TryParseExact(valore.Trim(), FormatiData, CultureInfo.InvariantCulture, DateTimeStyles.None, out data);

    /// <summary>
    /// Applica la regola di formato appropriata per <paramref name="schema"/>, se ne esiste una.
    /// <c>null</c> = nessuna regola applicabile (es. campo di testo libero) — non un fallimento, un
    /// «non expresso» che lascia la confidence dell'LLM come unico segnale.
    /// </summary>
    /// <param name="schema">Schema del campo (nome + tipo dichiarato).</param>
    /// <param name="valore">Valore estratto, già noto non-null/non-blank dal chiamante.</param>
    /// <param name="campiDellStessoDocumento">
    /// Gli altri campi estratti dallo stesso documento — usati per la coerenza anagrafica
    /// CF↔data di nascita/sesso (§4.3 punto 2), che richiede più campi dello stesso documento.
    /// </param>
    public static ValidazioneCampo? Valida(
        CampoSchema schema, string valore, IReadOnlyList<CampoEstratto> campiDellStessoDocumento)
    {
        if (schema.Nome == "CodiceFiscale")
            return ValidaCodiceFiscale(valore, campiDellStessoDocumento);

        if (schema.Nome.Contains("Iban", StringComparison.OrdinalIgnoreCase))
            return ValidaIban(valore);

        if (schema.Nome == "TfrMaturato")
            return ValidaTfrMaturato(valore, campiDellStessoDocumento);

        return schema.Tipo switch
        {
            "date" => ValidaData(valore),
            "decimal" => ValidaImporto(valore),
            _ => null,
        };
    }

    /// <summary>
    /// Codice fiscale italiano: formato a 16 caratteri + carattere di controllo reale (non solo
    /// regex — l'algoritmo ufficiale pari/dispari), più coerenza con <c>DataNascita</c>/<c>Sesso</c>
    /// se presenti tra i campi dello stesso documento (es. <c>DocumentoIdentita</c>).
    /// </summary>
    public static ValidazioneCampo ValidaCodiceFiscale(string valoreGrezzo, IReadOnlyList<CampoEstratto> campiDellStessoDocumento)
    {
        var cf = valoreGrezzo.Trim().ToUpperInvariant();
        if (cf.Length != 16 || !PatternCf.IsMatch(cf))
            return new ValidazioneCampo(false, "formato codice fiscale non riconosciuto (16 caratteri attesi)");

        var atteso = CarattereControllo(cf.AsSpan(0, 15));
        if (atteso != cf[15])
            return new ValidazioneCampo(false, $"carattere di controllo errato (atteso '{atteso}')");

        var dataNascita = campiDellStessoDocumento.FirstOrDefault(c => c.Nome == "DataNascita")?.Valore;
        var sesso = campiDellStessoDocumento.FirstOrDefault(c => c.Nome == "Sesso")?.Valore;
        var coerenza = ValidaCoerenzaAnagrafica(cf, dataNascita, sesso);
        return coerenza ?? new ValidazioneCampo(true, null);
    }

    /// <summary>
    /// Confronta il sesso/anno-mese-giorno di nascita codificati nei caratteri 7-11 del CF con
    /// <paramref name="dataNascita"/>/<paramref name="sesso"/> estratti separatamente dallo stesso
    /// documento. Restituisce <c>null</c> quando non c'è nulla da confrontare (nessuno dei due
    /// campi presente) — non un successo, un «non applicabile».
    /// </summary>
    public static ValidazioneCampo? ValidaCoerenzaAnagrafica(string cf, string? dataNascita, string? sesso)
    {
        if (string.IsNullOrWhiteSpace(dataNascita) && string.IsNullOrWhiteSpace(sesso))
            return null;

        var giornoCodificato = int.Parse(cf.AsSpan(9, 2), CultureInfo.InvariantCulture);
        var sessoCodificato = giornoCodificato > 40 ? "F" : "M";
        var giorno = giornoCodificato > 40 ? giornoCodificato - 40 : giornoCodificato;

        if (!string.IsNullOrWhiteSpace(sesso))
        {
            var sessoAtteso = sesso.Trim().ToUpperInvariant() switch
            {
                var s when s.StartsWith('M') => "M",
                var s when s.StartsWith('F') => "F",
                _ => null,
            };
            if (sessoAtteso is not null && sessoAtteso != sessoCodificato)
                return new ValidazioneCampo(false, $"sesso codificato nel CF ('{sessoCodificato}') non coerente col campo Sesso ('{sesso}')");
        }

        if (!string.IsNullOrWhiteSpace(dataNascita) && TryParseDataItaliana(dataNascita, out var dataParsata))
        {
            var meseCodificato = MeseDaLettera(cf[8]);
            var annoCodificato = int.Parse(cf.AsSpan(6, 2), CultureInfo.InvariantCulture);
            var annoCompleto = InferisciSecolo(annoCodificato, dataParsata.Year);

            if (meseCodificato is not null &&
                (dataParsata.Day != giorno || dataParsata.Month != meseCodificato || dataParsata.Year != annoCompleto))
            {
                return new ValidazioneCampo(
                    false,
                    $"data di nascita codificata nel CF ({annoCompleto:0000}-{meseCodificato:00}-{giorno:00}) " +
                    $"non coerente col campo DataNascita ('{dataNascita}')");
            }
        }

        return null;
    }

    /// <summary>IBAN: struttura + checksum reale ISO 7064 MOD 97-10 (non solo lunghezza/prefisso paese).</summary>
    public static ValidazioneCampo ValidaIban(string valoreGrezzo)
    {
        var iban = Regex.Replace(valoreGrezzo, @"\s+", "").ToUpperInvariant();
        if (iban.Length is < 15 or > 34 || !Regex.IsMatch(iban, "^[A-Z]{2}[0-9]{2}[A-Z0-9]+$"))
            return new ValidazioneCampo(false, "formato IBAN non riconosciuto");

        var riarrangiato = iban[4..] + iban[..4];
        var numerico = new StringBuilder(riarrangiato.Length * 2);
        foreach (var ch in riarrangiato)
            numerico.Append(char.IsDigit(ch) ? ch.ToString() : (ch - 'A' + 10).ToString(CultureInfo.InvariantCulture));

        var resto = BigInteger.Parse(numerico.ToString(), CultureInfo.InvariantCulture) % 97;
        return resto == 1
            ? new ValidazioneCampo(true, null)
            : new ValidazioneCampo(false, "checksum IBAN (ISO 7064 MOD 97-10) non valido");
    }

    /// <summary>Data plausibile: parsabile e con anno in un intervallo ragionevole (né un refuso da secoli fa, né un errore di battitura nel futuro remoto).</summary>
    public static ValidazioneCampo ValidaData(string valoreGrezzo)
    {
        if (!TryParseDataItaliana(valoreGrezzo, out var data))
            return new ValidazioneCampo(false, "data non interpretabile");

        return data.Year is >= AnnoMinimoPlausibile and <= AnnoMassimoPlausibile
            ? new ValidazioneCampo(true, null)
            : new ValidazioneCampo(false, $"anno {data.Year} fuori da un intervallo plausibile ({AnnoMinimoPlausibile}-{AnnoMassimoPlausibile})");
    }

    /// <summary>Importo plausibile: parsabile (dot o virgola decimale), non negativo, sotto un tetto generoso.</summary>
    public static ValidazioneCampo ValidaImporto(string valoreGrezzo)
    {
        if (!TryParseImporto(valoreGrezzo, out var importo))
            return new ValidazioneCampo(false, "importo non interpretabile come numero");

        if (importo < 0)
            return new ValidazioneCampo(false, "importo negativo non plausibile per un campo economico CQS");

        return importo <= ImportoMassimoPlausibile
            ? new ValidazioneCampo(true, null)
            : new ValidazioneCampo(false, $"importo {importo:0.00} sopra la soglia di plausibilità ({ImportoMassimoPlausibile:0})");
    }

    /// <summary>
    /// <c>TfrMaturato</c>: oltre alla
    /// validazione di importo standard, confronta col <c>NettoMensile</c> dello stesso documento
    /// quando presente. Il campo atteso è il TFR maturato COMPLESSIVO (accantonamento cumulato) — un
    /// valore sotto un mese di netto è il sintomo tipico di aver letto "TFR maturato nel periodo" (il
    /// rateo del solo mese, tipicamente RAL/162, un ordine di grandezza più piccolo) invece del
    /// complessivo: il bug reale trovato in R6 (7/7 casi su busta paga pulita, sempre a confidence
    /// 1.0 — "sicuro e sbagliato", nessun checksum esiste per gli importi che lo intercetti altrimenti).
    /// </summary>
    public static ValidazioneCampo ValidaTfrMaturato(string valoreGrezzo, IReadOnlyList<CampoEstratto> campiDellStessoDocumento)
    {
        var base_ = ValidaImporto(valoreGrezzo);
        if (!base_.Valido)
            return base_;

        var nettoMensileGrezzo = campiDellStessoDocumento.FirstOrDefault(c => c.Nome == "NettoMensile")?.Valore;
        if (nettoMensileGrezzo is null)
            return base_;

        if (!TryParseImporto(valoreGrezzo, out var tfr) || !TryParseImporto(nettoMensileGrezzo, out var netto))
            return base_;

        return tfr > 0 && tfr < netto
            ? new ValidazioneCampo(
                false,
                $"TFR maturato ({tfr:0.00}) inferiore al netto mensile ({netto:0.00}): probabile lettura del rateo 'nel periodo' anziché del complessivo")
            : base_;
    }

    /// <summary>Parsing di un importo (dot o virgola decimale) condiviso da tutte le regole economiche.</summary>
    private static bool TryParseImporto(string valoreGrezzo, out decimal importo)
    {
        var valore = valoreGrezzo.Trim();
        if (decimal.TryParse(valore, NumberStyles.Any, CultureInfo.InvariantCulture, out importo))
            return true;

        var stileItaliano = valore.Replace(".", "").Replace(",", ".");
        return decimal.TryParse(stileItaliano, NumberStyles.Any, CultureInfo.InvariantCulture, out importo);
    }

    private static char CarattereControllo(ReadOnlySpan<char> primi15)
    {
        var somma = 0;
        for (var i = 0; i < primi15.Length; i++)
        {
            var posizione = i + 1; // 1-indexed
            somma += posizione % 2 == 1 ? TabellaDispari[primi15[i]] : ValorePari(primi15[i]);
        }
        return (char)('A' + somma % 26);
    }

    private static int ValorePari(char c) => char.IsDigit(c) ? c - '0' : c - 'A';

    private static int? MeseDaLettera(char lettera) => lettera switch
    {
        'A' => 1, 'B' => 2, 'C' => 3, 'D' => 4, 'E' => 5, 'H' => 6,
        'L' => 7, 'M' => 8, 'P' => 9, 'R' => 10, 'S' => 11, 'T' => 12,
        _ => null,
    };

    /// <summary>Il CF codifica solo le ultime due cifre dell'anno: sceglie il secolo più vicino all'anno atteso (il campo DataNascita, quando presente, disambigua).</summary>
    private static int InferisciSecolo(int annoDueCifre, int annoAtteso)
    {
        var candidati = new[] { 1900 + annoDueCifre, 2000 + annoDueCifre };
        return candidati.MinBy(c => Math.Abs(c - annoAtteso));
    }
}
