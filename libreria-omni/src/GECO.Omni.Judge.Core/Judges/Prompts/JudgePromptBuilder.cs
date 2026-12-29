using System.Text;
using GECO.Omni.Judge;

namespace GECO.Omni.Judge.Core.Judges.Prompts;

/// <summary>
/// Costruisce il prompt deterministico per il judge LLM: sezioni <c>&lt;rubric&gt;</c>,
/// <c>&lt;subject&gt;</c>, <c>&lt;evidence id="..."&gt;</c>. Le evidenze sono presentate come
/// fatti neutri raccolti dal sistema (mitigazione sycophancy verso il soggetto, §7).
/// </summary>
internal static class JudgePromptBuilder
{
    public static string Build(Rubric rubric, JudgmentSubject subject, IReadOnlyList<Evidence> evidence)
    {
        var sb = new StringBuilder();

        sb.Append("<rubric id=\"").Append(rubric.RubricId).Append("\" version=\"").Append(rubric.Version).Append("\">\n");
        sb.Append(rubric.Title).Append('\n');
        if (!string.IsNullOrWhiteSpace(rubric.Description))
            sb.Append(rubric.Description).Append('\n');
        if (!string.IsNullOrWhiteSpace(rubric.SystemGuidance))
            sb.Append(rubric.SystemGuidance).Append('\n');
        AppendCriteria(sb, rubric.Criteria, depth: 0);
        sb.Append("</rubric>\n\n");

        sb.Append("<subject>\n").Append(DescribeSubject(subject)).Append("\n</subject>\n\n");

        foreach (var item in evidence)
        {
            sb.Append("<evidence id=\"").Append(item.EvidenceId)
              .Append("\" kind=\"").Append(item.Kind)
              .Append("\" severity=\"").Append(item.Severity)
              .Append("\">\n").Append(item.Content).Append("\n</evidence>\n");
        }

        sb.Append(
            "\nValuta il soggetto esclusivamente sulla base delle evidenze fornite sopra. " +
            "Le evidenze sono fatti neutri raccolti dal sistema — non affermazioni del soggetto da dare per buone. " +
            "Per ogni criterio foglia della rubrica, produci un finding con outcome, punteggio grezzo nella scala " +
            "nativa del criterio, confidenza, severità, motivazione e citazioni (attributo id delle evidenze). " +
            "Cita sempre almeno un'evidenza per ogni finding con esito diverso da Pass.");

        return sb.ToString();
    }

    private static void AppendCriteria(StringBuilder sb, IReadOnlyList<RubricCriterion> criteria, int depth)
    {
        var indent = new string(' ', depth * 2);
        foreach (var criterion in criteria)
        {
            if (criterion.Children is { Count: > 0 } children)
            {
                sb.Append(indent).Append("- ").Append(criterion.Title).Append(" (categoria)\n");
                AppendCriteria(sb, children, depth + 1);
            }
            else
            {
                sb.Append(indent).Append("- [").Append(criterion.CriterionId).Append("] ").Append(criterion.Title)
                  .Append(" (scala: ").Append(criterion.Scale).Append(", peso: ").Append(criterion.Weight);
                if (criterion.Gating)
                    sb.Append(", GATING");
                sb.Append(")\n").Append(indent).Append("  Guida: ").Append(criterion.Guidance).Append('\n');
            }
        }
    }

    private static string DescribeSubject(JudgmentSubject subject) => subject switch
    {
        JudgmentSubject.AgentOutput s =>
            $"Output dell'agente '{s.ProfileName}' (run {s.RunId}).\n" +
            $"Messaggio utente: {s.UserMessage}\n" +
            $"Risposta finale dell'agente: {s.FinalText}",
        JudgmentSubject.TestRun s =>
            $"Esecuzione della suite di test '{s.SuiteName}'" +
            (s.ScenarioId is null ? "" : $" (scenario '{s.ScenarioId}')") +
            $" sull'applicativo '{s.TargetApplication}'.",
        JudgmentSubject.Application s =>
            $"Applicativo '{s.ApplicationName}' in ambiente '{s.Environment}'.",
        JudgmentSubject.Document s =>
            $"Documento: {s.Uri}.",
        JudgmentSubject.Custom s =>
            $"Soggetto custom di tipo '{s.Kind}': " +
            string.Join(", ", s.Properties.Select(p => $"{p.Key}={p.Value}")),
        _ => throw new ArgumentOutOfRangeException(nameof(subject), subject, "Variante di JudgmentSubject non riconosciuta."),
    };
}
