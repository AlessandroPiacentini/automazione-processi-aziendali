using GECO.Omni.Cqs.Core;
using Xunit;

namespace GECO.Omni.Cqs.Core.Tests;

public class StubSicLookupTests
{
    [Fact]
    public async Task Restituisce_sempre_esito_positivo_con_nota_di_stub_esplicita()
    {
        var risultato = await new StubSicLookup().VerificaAsync("RSSMRA80A01H501U");

        Assert.True(risultato.EsitoPositivo);
        Assert.Contains("Stub", risultato.Note);
        Assert.Contains("nessuna integrazione", risultato.Note, StringComparison.OrdinalIgnoreCase);
    }
}
