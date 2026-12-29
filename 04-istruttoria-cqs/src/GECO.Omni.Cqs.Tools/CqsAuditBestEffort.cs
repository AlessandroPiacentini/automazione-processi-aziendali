using GECO.Omni.Cqs;
using Microsoft.Extensions.Logging;

namespace GECO.Omni.Cqs.Tools;

/// <summary>
/// Scrittura best-effort su <see cref="ICqsAuditTrail"/> per i tool CQS (FASE 10): se non cablato
/// (<see langword="null"/>, host senza audit) o se la scrittura fallisce, il tool ha già prodotto il
/// suo risultato per il chiamante e non deve fallire per un problema di sola tracciabilità.
/// </summary>
internal static class CqsAuditBestEffort
{
    public static async Task ChiamataToolAsync(
        ICqsAuditTrail? auditTrail, ILogger logger, string nomeTool, string praticaId, string esito, CancellationToken ct)
    {
        if (auditTrail is null)
            return;

        try
        {
            await auditTrail.RegistraChiamataToolAsync(praticaId, nomeTool, CqsToolsConstants.ProfiloIstruttore, esito, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "{ToolName}: scrittura sull'audit trail fallita per la pratica '{PraticaId}'.", nomeTool, praticaId);
        }
    }

    public static async Task EstrazioneAsync(
        ICqsAuditTrail? auditTrail, ILogger logger, string nomeTool, string praticaId,
        DocumentoPratica documento, CampoEstratto campo, CancellationToken ct)
    {
        if (auditTrail is null)
            return;

        try
        {
            await auditTrail.RegistraEstrazioneAsync(praticaId, documento, campo, CqsToolsConstants.ProfiloIstruttore, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "{ToolName}: scrittura sull'audit trail fallita per la pratica '{PraticaId}', campo '{Campo}'.", nomeTool, praticaId, campo.Nome);
        }
    }

    public static async Task VerdettoJudgeAsync(
        ICqsAuditTrail? auditTrail, ILogger logger, string nomeTool, string praticaId, string rubricId, string outcome, CancellationToken ct)
    {
        if (auditTrail is null)
            return;

        try
        {
            await auditTrail.RegistraVerdettoJudgeAsync(praticaId, rubricId, outcome, CqsToolsConstants.ProfiloIstruttore, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "{ToolName}: scrittura sull'audit trail fallita per la pratica '{PraticaId}'.", nomeTool, praticaId);
        }
    }
}
