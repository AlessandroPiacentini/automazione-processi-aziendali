namespace GECO.Omni.Cqs;

/// <summary>
/// Esito del riscontro incrociato tra i valori estratti da documenti diversi della stessa pratica
/// (es. reddito CU vs busta paga — §3.3 del piano). Il gate di coerenza vero e proprio (FASE 4) è
/// realizzato con AI-as-a-judge (<c>GECO.Omni.Judge.*</c>); questo record è l'esito leggero usato
/// dal tool <c>valuta_coerenza</c> e dai controlli deterministici preliminari.
/// </summary>
/// <param name="Coerente">True quando nessuna incongruenza è stata rilevata.</param>
/// <param name="Incongruenze">Descrizioni delle incongruenze rilevate tra i documenti.</param>
/// <param name="Motivazioni">Motivazioni testuali a supporto dell'esito.</param>
public sealed record CoerenzaResult(
    bool Coerente,
    IReadOnlyList<string> Incongruenze,
    IReadOnlyList<string> Motivazioni);
