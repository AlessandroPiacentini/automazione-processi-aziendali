using System.Text.Json.Serialization;

namespace GECO.Omni.Judge;

/// <summary>
/// Cosa viene giudicato. Discriminated union chiusa (5 varianti), estendibile per casi
/// custom tramite <see cref="Custom"/>. Serializzata polimorficamente da System.Text.Json
/// usando la proprietà discriminante <c>type</c>.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(AgentOutput), "agent-output")]
[JsonDerivedType(typeof(TestRun), "test-run")]
[JsonDerivedType(typeof(Application), "application")]
[JsonDerivedType(typeof(Document), "document")]
[JsonDerivedType(typeof(Custom), "custom")]
public abstract record JudgmentSubject(string SubjectId)
{
    /// <summary>Output di un agente Omni: una risposta generata durante un run.</summary>
    /// <param name="SubjectId">Identificativo univoco del soggetto giudicato.</param>
    /// <param name="ProfileName">Nome del profilo agente che ha prodotto l'output.</param>
    /// <param name="RunId">Identificativo del run da cui proviene l'output.</param>
    /// <param name="UserMessage">Messaggio utente che ha originato la risposta.</param>
    /// <param name="FinalText">Testo finale prodotto dall'agente.</param>
    public sealed record AgentOutput(
        string SubjectId,
        string ProfileName,
        string RunId,
        string UserMessage,
        string FinalText) : JudgmentSubject(SubjectId);

    /// <summary>Esecuzione di un test/scenario su un applicativo target.</summary>
    /// <param name="SubjectId">Identificativo univoco del soggetto giudicato.</param>
    /// <param name="SuiteName">Nome della suite di test.</param>
    /// <param name="ScenarioId">Identificativo dello scenario, se applicabile.</param>
    /// <param name="TargetApplication">Applicativo sotto test.</param>
    public sealed record TestRun(
        string SubjectId,
        string SuiteName,
        string? ScenarioId,
        string TargetApplication) : JudgmentSubject(SubjectId);

    /// <summary>Un applicativo intero, osservato in un ambiente (es. monitoraggio produzione).</summary>
    /// <param name="SubjectId">Identificativo univoco del soggetto giudicato.</param>
    /// <param name="ApplicationName">Nome dell'applicativo.</param>
    /// <param name="Environment">Ambiente di esecuzione (es. "dev", "staging", "prod").</param>
    public sealed record Application(
        string SubjectId,
        string ApplicationName,
        string Environment) : JudgmentSubject(SubjectId);

    /// <summary>Un documento (contenuto testuale o strutturato) da valutare.</summary>
    /// <param name="SubjectId">Identificativo univoco del soggetto giudicato.</param>
    /// <param name="Uri">Riferimento al documento.</param>
    public sealed record Document(
        string SubjectId,
        string Uri) : JudgmentSubject(SubjectId);

    /// <summary>Soggetto custom per casi non coperti dalle varianti standard.</summary>
    /// <param name="SubjectId">Identificativo univoco del soggetto giudicato.</param>
    /// <param name="Kind">Discriminatore applicativo del soggetto custom.</param>
    /// <param name="Properties">Proprietà libere chiave-valore che descrivono il soggetto.</param>
    public sealed record Custom(
        string SubjectId,
        string Kind,
        IReadOnlyDictionary<string, string> Properties) : JudgmentSubject(SubjectId);
}
