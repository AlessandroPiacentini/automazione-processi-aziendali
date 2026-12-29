namespace GECO.Omni.Istruttoria;

/// <summary>
/// Un errore di validazione di una definizione, sempre con posizione nel file sorgente — mai uno
/// stacktrace (spec §3.4). <see cref="Regola"/> è l'id della regola violata (es. <c>"V3"</c>, o
/// <c>"sintassi"</c> per un errore di parsing YAML) — usato dai test per provare che ogni regola V1–V18
/// abbia almeno un caso negativo coperto.
/// </summary>
public sealed record ErroreDefinizione(string File, int Riga, int Colonna, string Messaggio, string Regola);

/// <summary>Esito della validazione di una <c>DefinizioneFascicolo</c> (spec §3.4, regole V1–V18).</summary>
public sealed record RisultatoValidazione(bool Valida, IReadOnlyList<ErroreDefinizione> Errori)
{
    /// <summary>Nessun errore di validazione.</summary>
    public static readonly RisultatoValidazione Successo = new(true, []);
}
