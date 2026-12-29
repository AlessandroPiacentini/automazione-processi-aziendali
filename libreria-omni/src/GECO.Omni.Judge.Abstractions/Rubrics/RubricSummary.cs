namespace GECO.Omni.Judge;

/// <summary>Riepilogo di una rubrica disponibile, senza l'albero completo dei criteri.</summary>
/// <param name="RubricId">Identificativo della rubrica.</param>
/// <param name="Version">Versione semver.</param>
/// <param name="Title">Titolo leggibile.</param>
public sealed record RubricSummary(string RubricId, string Version, string Title);
