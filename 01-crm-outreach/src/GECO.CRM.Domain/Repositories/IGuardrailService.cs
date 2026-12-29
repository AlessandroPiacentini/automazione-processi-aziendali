using GECO.CRM.Domain.Entities;

namespace GECO.CRM.Domain.Repositories;

/// <summary>
/// Il kill switch — tre vie indipendenti convergono qui: env (<c>CRM_SENDING_DISABLED</c>,
/// valutata a ogni chiamata, prima di qualunque lettura dal DB — funziona anche se il DB è irraggiungibile),
/// MCP (solo <see cref="DisableAsync"/>: nessun tool riabilita), UI (<see cref="EnableAsync"/> e
/// <see cref="DisableAsync"/> entrambi disponibili).
/// </summary>
public interface IGuardrailService
{
    /// <summary>Vero solo se sia lo scope globale sia (se <paramref name="verticalId"/> è valorizzato) quello del verticale sono abilitati.</summary>
    Task<bool> IsSendingEnabledAsync(Guid? verticalId, CancellationToken cancellationToken = default);

    /// <summary><paramref name="scope"/> già risolto dal chiamante: <c>"global"</c> oppure <c>"vertical:{key}"</c>.</summary>
    Task DisableAsync(string scope, string reason, string by, CancellationToken cancellationToken = default);

    /// <summary>Non tracciato in un campo proprio: <paramref name="by"/> è nella firma per l'audit del chiamante (log/MCP), non persistito sull'entità.</summary>
    Task EnableAsync(string scope, string by, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<GuardrailState>> GetAllStatesAsync(CancellationToken cancellationToken = default);
}
