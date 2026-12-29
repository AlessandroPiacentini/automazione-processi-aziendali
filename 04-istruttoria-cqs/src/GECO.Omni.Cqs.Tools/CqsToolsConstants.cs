namespace GECO.Omni.Cqs.Tools;

/// <summary>
/// Costanti condivise dai tool CQS. <see cref="ProfiloIstruttore"/> è l'<c>actor</c> registrato in
/// <see cref="ICqsAuditTrail"/> (FASE 10) — un solo profilo agente nel demo (<c>cqs-istruttore</c>,
/// cablato in <c>App.CqsDemo/Program.cs</c>), quindi una costante basta: se in futuro più profili
/// dovessero condividere questi tool, andrà passato come parametro invece che hardcodato.
/// </summary>
internal static class CqsToolsConstants
{
    public const string ProfiloIstruttore = "cqs-istruttore";
}
