namespace GECO.Omni.Judge;

/// <summary>
/// Porta per l'invio di notifiche quando una <see cref="IJudgePolicy"/> decide
/// <see cref="PolicyAction.Alert"/>. Implementazioni concrete (webhook, log) vivono nel
/// pacchetto <c>GECO.Omni.Judge.Monitoring</c>.
/// </summary>
public interface IAlertSink
{
    /// <summary>Identificativo del sink (es. "webhook", "log"). Usato per diagnostica.</summary>
    string SinkId { get; }

    /// <summary>
    /// Invia l'alert. Un fallimento di questo metodo non deve mai propagarsi al chiamante in modo
    /// da bloccare la pipeline di giudizio: gli orchestratori (es. <c>JudgeMonitoringWorker</c>)
    /// devono comunque intercettare e loggare eventuali eccezioni per-sink.
    /// </summary>
    Task SendAsync(AlertPayload payload, CancellationToken ct = default);
}
