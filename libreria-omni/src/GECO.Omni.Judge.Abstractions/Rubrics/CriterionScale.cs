namespace GECO.Omni.Judge;

/// <summary>Scala su cui viene valutato un <see cref="RubricCriterion"/>.</summary>
public enum CriterionScale
{
    /// <summary>Pass/fail.</summary>
    Binary,

    /// <summary>Scala Likert a 5 livelli (1-5).</summary>
    Likert5,

    /// <summary>Punteggio 0-100.</summary>
    Score0To100,

    /// <summary>Severità: info/warning/error/critical.</summary>
    Severity
}
