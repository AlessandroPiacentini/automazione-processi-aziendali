namespace GECO.Omni.Cqs.Server.Registro;

/// <summary>Una voce del registro — proiezione di <c>GECO.Omni.Audit.AuditEvent</c> senza <c>InputHash</c>/gli hash di stato (interni alla catena, non parte del contratto pubblico dell'API).</summary>
public sealed record VoceRegistroDto(string Id, DateTime Data, string Autore, string Azione, string Bersaglio, string Esito);

public sealed record RegistroPraticaDto(string PraticaId, bool IntegritaVerificata, IReadOnlyList<VoceRegistroDto> Voci);
