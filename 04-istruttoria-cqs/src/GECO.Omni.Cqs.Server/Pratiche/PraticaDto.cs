namespace GECO.Omni.Cqs.Server.Pratiche;

public sealed record DocumentoDto(
    string Id,
    string TipoDocumentoId,
    string TipoOrigine,
    decimal? ClassificazioneConfidenza,
    string NomeFile,
    string Formato,
    string Stato,
    DateTimeOffset CaricatoIl);

public sealed record PraticaDto(
    string Id,
    string TenantId,
    string? RiferimentoEsterno,
    string DefinizioneId,
    string Variante,
    string VarianteOrigine,
    DateOnly DataIstruttoria,
    string Stato,
    DateTimeOffset CreataIl,
    string CreataDa,
    IReadOnlyList<DocumentoDto> Documenti);

public sealed record CreaPraticaRequest(
    string DefinizioneId,
    string? Variante,
    DateOnly? DataIstruttoria,
    string? RiferimentoEsterno);

public sealed record AggiornaPraticaRequest(
    string? Variante,
    DateOnly? DataIstruttoria,
    string? RiferimentoEsterno);

public sealed record RispostaCaricamentoDocumento(string Id, string TipoDocumentoId, decimal? Confidenza, string Metodo);
