using System.Text.RegularExpressions;

namespace GECO.Omni.Judge.Core.Pipelines.Steps;

/// <summary>
/// Allowlist per il formato del TenantId, condivisa da tutta la pipeline. Stessa regola
/// applicata in Memory (<c>FilePerTenantConnectionFactory</c>): solo alfanumerico, underscore,
/// trattino — esclude esplicitamente <c>/</c>, <c>\</c>, <c>.</c>, spazi, path traversal.
/// </summary>
internal static partial class TenantIdValidator
{
    /// <summary>True se <paramref name="tenantId"/> è non vuoto e rispetta l'allowlist.</summary>
    public static bool IsValid(string? tenantId) =>
        !string.IsNullOrWhiteSpace(tenantId) && ValidTenantIdRegex().IsMatch(tenantId);

    [GeneratedRegex("^[a-zA-Z0-9_-]+$")]
    private static partial Regex ValidTenantIdRegex();
}
