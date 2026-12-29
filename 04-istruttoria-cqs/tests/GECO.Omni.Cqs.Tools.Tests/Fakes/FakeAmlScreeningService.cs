using GECO.Omni.Cqs;

namespace GECO.Omni.Cqs.Tools.Tests.Fakes;

/// <summary>Fake di <see cref="IAmlScreeningService"/>: restituisce l'esito precostituito e registra gli argomenti dell'ultima chiamata.</summary>
internal sealed class FakeAmlScreeningService(AmlScreeningResult rispostaFissa) : IAmlScreeningService
{
    public string? UltimoClienteId { get; private set; }
    public string? UltimoNominativo { get; private set; }

    public Task<AmlScreeningResult> VerificaAsync(string clienteId, string nominativoCompleto, CancellationToken ct = default)
    {
        UltimoClienteId = clienteId;
        UltimoNominativo = nominativoCompleto;
        return Task.FromResult(rispostaFissa);
    }
}
