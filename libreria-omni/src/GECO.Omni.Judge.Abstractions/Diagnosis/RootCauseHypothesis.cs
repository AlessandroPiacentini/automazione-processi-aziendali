namespace GECO.Omni.Judge;

/// <summary>Una possibile causa radice individuata durante una <see cref="Diagnosis"/>.</summary>
/// <param name="Title">Titolo sintetico dell'ipotesi.</param>
/// <param name="Confidence">Confidenza in [0,1] su questa ipotesi.</param>
/// <param name="Reasoning">Ragionamento che motiva l'ipotesi.</param>
/// <param name="Citations">Evidenze (originali o raccolte durante l'investigazione) che la motivano.</param>
public sealed record RootCauseHypothesis(
    string Title,
    double Confidence,
    string Reasoning,
    IReadOnlyList<EvidenceRef> Citations);
