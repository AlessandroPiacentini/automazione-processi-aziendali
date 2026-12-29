using System.Diagnostics;

namespace GECO.Omni.Judge.Core.Diagnostics;

/// <summary>
/// Sorgente <see cref="ActivitySource"/> interna del motore di giudizio: emette uno span padre
/// per l'intera pipeline (<c>judge.pipeline</c>, tag tenant/rubricId/outcome/judgeKind) e uno
/// span figlio per ogni step (<c>judge.step.{StepName}</c>). Judge.Telemetry espone una facade
/// pubblica (<c>JudgeActivitySource</c>) con lo stesso <see cref="Name"/>/<see cref="Version"/>,
/// così un listener registrato su quel nome riceve le attività da entrambe le sorgenti — stesso
/// pattern di <c>MemoryCoreActivitySource</c>/<c>MemoryActivitySource</c> in Memory.
/// </summary>
internal static class JudgeCoreActivitySource
{
    public const string Name = "GECO.Omni.Judge";
    public const string Version = "1.0.0";

    public static readonly ActivitySource Instance = new(Name, Version);
}
