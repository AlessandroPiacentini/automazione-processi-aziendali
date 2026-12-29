namespace GECO.Omni.Cqs;

/// <summary>Una pratica CQS in istruttoria: la platea determina la coda gestionale e la checklist documentale.</summary>
/// <param name="Id">Identificativo univoco della pratica.</param>
/// <param name="TenantId">Tenant proprietario della pratica.</param>
/// <param name="Platea">Platea del cliente (dipendente privato, pubblico/NoiPA, o pensionato INPS).</param>
/// <param name="Documenti">Documenti caricati nella pratica.</param>
public sealed record Pratica(
    string Id,
    string TenantId,
    Platea Platea,
    IReadOnlyList<DocumentoPratica> Documenti);
