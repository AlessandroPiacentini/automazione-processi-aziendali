namespace GECO.Omni.Istruttoria;

/// <summary>Un nodo dell'albero sintattico di un'espressione (spec §3.6).</summary>
public abstract record NodoEspressione;

/// <summary>Un letterale decimale.</summary>
public sealed record NodoLetteraleDecimale(decimal Valore) : NodoEspressione;

/// <summary>Un letterale stringa (fra apici singoli nel sorgente).</summary>
public sealed record NodoLetteraleStringa(string Valore) : NodoEspressione;

/// <summary>Il letterale <c>true</c> o <c>false</c>.</summary>
public sealed record NodoLetteraleBooleano(bool Valore) : NodoEspressione;

/// <summary>Il letterale <c>null</c>.</summary>
public sealed record NodoLetteraleNullo : NodoEspressione;

/// <summary>Un riferimento a un campo o a una variabile di contesto, risolto a tempo di valutazione.</summary>
public sealed record NodoIdentificatore(string Nome) : NodoEspressione;

/// <summary>Una chiamata a una delle funzioni della whitelist (spec §3.6) — mai altro, garantito da <see cref="Parser"/>.</summary>
public sealed record NodoChiamataFunzione(string Nome, IReadOnlyList<NodoEspressione> Argomenti) : NodoEspressione;

/// <summary>Un operatore binario: aritmetico, di confronto o logico.</summary>
public sealed record NodoOperazioneBinaria(string Operatore, NodoEspressione Sinistra, NodoEspressione Destra) : NodoEspressione;

/// <summary>Un operatore unario prefisso: <c>!</c> o <c>-</c>.</summary>
public sealed record NodoOperazioneUnaria(string Operatore, NodoEspressione Operando) : NodoEspressione;

/// <summary>Un'espressione sintatticamente non valida — parentesi non bilanciate, token inatteso, chiamata a una funzione fuori whitelist. Sempre con posizione, mai uno stacktrace generico.</summary>
public sealed class ErroreSintassiEspressioneException(string messaggio, int posizione) : Exception(messaggio)
{
    /// <summary>L'offset carattere nell'espressione sorgente dove è stato trovato il problema.</summary>
    public int Posizione { get; } = posizione;
}
