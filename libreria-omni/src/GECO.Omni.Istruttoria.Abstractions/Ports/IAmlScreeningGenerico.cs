namespace GECO.Omni.Istruttoria;

/// <summary>Esito di uno screening AML/PEP (spec §3.2, sezione <c>aml</c>) — indipendente dal dominio che lo usa.</summary>
public sealed record EsitoScreeningAmlGenerico(bool Match, string? MotivoMatch, string Livello);

/// <summary>
/// Screening antiriciclaggio/PEP generico.
/// Non riusa <c>IAmlScreeningService</c> (<c>Cqs.Abstractions</c>) direttamente: farlo
/// inverterebbe la direzione di dipendenza stabilita in tutta questa spec (<c>Cqs.*</c> dipende da
/// <c>Istruttoria.Abstractions</c> — es. <c>QuotaCedibileCalcoloDominio</c> — mai il contrario). Il
/// contratto è comunque già generico (<c>clienteId</c>/<c>nominativoCompleto</c>, nessun tipo
/// CQS-specifico): l'implementazione reale in <c>Cqs.Core</c> adatta <c>IAmlScreeningService</c>
/// esistente con un wrapper sottile, stesso principio di <c>QuotaCedibileCalcoloDominio</c>.
/// </summary>
public interface IAmlScreeningGenerico
{
    /// <summary>Verifica il nominativo (composto dai campi dichiarati in <c>aml.campo_soggetto</c>) contro la lista di screening configurata.</summary>
    Task<EsitoScreeningAmlGenerico> VerificaAsync(string clienteId, string nominativoCompleto, CancellationToken ct = default);
}
