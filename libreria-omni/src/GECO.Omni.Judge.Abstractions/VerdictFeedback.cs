namespace GECO.Omni.Judge;

/// <summary>Feedback umano su un <see cref="Verdict"/>, usato per alimentare la calibrazione del judge.</summary>
public enum VerdictFeedback
{
    /// <summary>Il revisore umano concorda col verdetto.</summary>
    Agree,

    /// <summary>Il revisore umano non concorda col verdetto.</summary>
    Disagree,

    /// <summary>Il revisore umano concorda solo parzialmente.</summary>
    PartiallyAgree
}
