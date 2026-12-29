namespace GECO.Omni.Cqs;

/// <summary>Esito (fittizio nel demo) di una verifica di merito/SIC. Vedi <see cref="ISicLookup"/>.</summary>
/// <param name="EsitoPositivo">True se l'esito simulato è favorevole.</param>
/// <param name="Note">Descrizione dell'esito, incluso il disclaimer di stub quando applicabile.</param>
public sealed record SicLookupResult(bool EsitoPositivo, string Note);
