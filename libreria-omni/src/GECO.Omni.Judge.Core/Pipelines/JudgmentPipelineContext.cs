using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Pipelines;

/// <summary>
/// State-bag mutabile che attraversa tutti gli step della pipeline di giudizio (§6.2).
/// Gli step leggono e scrivono su questo context; <see cref="JudgmentPipeline"/> orchestra l'ordine.
/// </summary>
internal sealed class JudgmentPipelineContext
{
    /// <summary>Richiesta originale del chiamante.</summary>
    public required JudgmentRequest Request { get; init; }

    /// <summary>Rubrica risolta da <c>RubricResolutionStep</c>.</summary>
    public Rubric? Rubric { get; set; }

    /// <summary>Evidenze raccolte, normalizzate e sottoposte a budgeting.</summary>
    public List<Evidence> Evidence { get; } = [];

    /// <summary>Numero di evidenze omesse dal budgeting per rientrare in <c>MaxEvidenceTokens</c>.</summary>
    public int OmittedEvidenceCount { get; set; }

    /// <summary>Verdetto emesso da <c>JudgeStep</c>.</summary>
    public Verdict? Verdict { get; set; }

    /// <summary>Diagnosi prodotta da <c>DiagnosisStep</c>, se eseguito.</summary>
    public Diagnosis? Diagnosis { get; set; }

    /// <summary>Decisioni di policy accumulate da <c>PolicyStep</c>.</summary>
    public List<PolicyDecision> Decisions { get; } = [];

    /// <summary>
    /// Se impostato a true da uno step, la pipeline interrompe l'esecuzione dei restanti step
    /// (vedi <see cref="JudgmentPipeline"/>).
    /// </summary>
    public bool IsShortCircuited { get; set; }
}
