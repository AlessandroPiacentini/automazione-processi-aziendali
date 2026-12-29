namespace GECO.Omni.Judge;

/// <summary>Esito del controllo quota di <see cref="IJudgeQuotaPolicy.CheckAsync"/>.</summary>
/// <param name="Allowed">
/// In V1 sempre true (soft quota, coerente con <c>IMemoryQuotaPolicy</c>): il superamento non
/// blocca mai un giudizio, produce solo un <see cref="Warning"/> da registrare in audit.
/// </param>
/// <param name="Warning">Messaggio di warning se la soglia giornaliera è superata, altrimenti null.</param>
public sealed record JudgeQuotaCheckResult(bool Allowed, string? Warning = null);
