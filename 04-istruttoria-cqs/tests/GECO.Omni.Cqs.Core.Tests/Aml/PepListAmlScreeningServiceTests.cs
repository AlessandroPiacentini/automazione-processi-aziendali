using GECO.Omni.Cqs;
using GECO.Omni.Cqs.Core;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

public class PepListAmlScreeningServiceTests : IDisposable
{
    private readonly string _percorsoTemp = Path.Combine(Path.GetTempPath(), $"pep-test-{Guid.NewGuid():N}.json");

    public PepListAmlScreeningServiceTests()
    {
        File.WriteAllText(_percorsoTemp, """
            {
              "nota": "Fixture di test, interamente fittizia.",
              "voci": [
                { "nominativo": "Giulia Ferrari Test", "codiceFiscale": "FRRGLI80A41H501W", "motivo": "PEP di test (caso 8 della galleria).", "livello": "Alto" }
              ]
            }
            """);
    }

    public void Dispose() => File.Delete(_percorsoTemp);

    private PepListAmlScreeningService CreaServizio() => new(new AmlScreeningOptions { PercorsoLista = _percorsoTemp });

    [Fact]
    public async Task Nominativo_in_lista_produce_match_con_livello_alto()
    {
        var risultato = await CreaServizio().VerificaAsync("cliente-1", "Giulia Ferrari Test");

        Assert.True(risultato.Match);
        Assert.Equal(LivelloRischio.Alto, risultato.Livello);
        Assert.NotNull(risultato.MotivoMatch);
    }

    [Fact]
    public async Task Nominativo_non_in_lista_non_produce_match()
    {
        var risultato = await CreaServizio().VerificaAsync("cliente-2", "Mario Rossi Qualunque");

        Assert.False(risultato.Match);
        Assert.Equal(LivelloRischio.Basso, risultato.Livello);
        Assert.Null(risultato.MotivoMatch);
    }

    [Fact]
    public async Task Confronto_ignora_maiuscole_minuscole_e_spazi_estranei()
    {
        var risultato = await CreaServizio().VerificaAsync("cliente-3", "  giulia ferrari test  ");

        Assert.True(risultato.Match);
    }

    [Fact]
    public async Task Lista_mancante_non_produce_mai_match()
    {
        var percorsoInesistente = Path.Combine(Path.GetTempPath(), $"non-esiste-{Guid.NewGuid():N}.json");
        var servizio = new PepListAmlScreeningService(new AmlScreeningOptions { PercorsoLista = percorsoInesistente });

        var risultato = await servizio.VerificaAsync("cliente-4", "Chiunque");

        Assert.False(risultato.Match);
    }
}
