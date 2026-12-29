namespace GECO.Omni.Judge.Core.Judges;

/// <summary>
/// Marcatore per il judge euristico: nessun membro proprio, serve solo a risolvere via DI
/// un'istanza distinta da <see cref="IJudge"/> (che risolve <c>LlmJudge</c>) in <c>JudgeStep</c>,
/// che deve poter invocare entrambi separatamente per fondere i finding di una rubrica mista.
/// </summary>
internal interface IHeuristicJudge : IJudge;
