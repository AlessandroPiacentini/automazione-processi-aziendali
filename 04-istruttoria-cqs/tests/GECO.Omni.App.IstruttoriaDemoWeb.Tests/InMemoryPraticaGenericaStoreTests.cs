using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Istruttoria;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// F2.9 (`07-roadmap-work-package.md`): prima di questo WP il contenuto dei documenti era indicizzato
/// solo per <c>(tenant, documentoId)</c> — un <c>documentoId</c> generato dal nome file (come faceva
/// <c>AnteprimaCaricamento</c>) rendeva plausibile la collisione fra due pratiche diverse dello stesso
/// tenant con un documento dallo stesso nome file (es. due candidati che caricano entrambi "ObisM.pdf").
/// Zero LLM: prova diretta sullo store reale della demo, non un fake.
/// </summary>
public class InMemoryPraticaGenericaStoreTests
{
    [Fact]
    public async Task Due_pratiche_con_lo_stesso_id_documento_mantengono_contenuti_separati()
    {
        var store = new InMemoryPraticaGenericaStore();
        await store.SaveDocumentContentAsync("tenant-1", "pratica-A", "obis-m", new MemoryStream([0xA, 0xA]));
        await store.SaveDocumentContentAsync("tenant-1", "pratica-B", "obis-m", new MemoryStream([0xB, 0xB]));

        await using var contenutoA = await store.GetDocumentContentAsync("tenant-1", "pratica-A", "obis-m");
        await using var contenutoB = await store.GetDocumentContentAsync("tenant-1", "pratica-B", "obis-m");
        using var bufferA = new MemoryStream(); await contenutoA!.CopyToAsync(bufferA);
        using var bufferB = new MemoryStream(); await contenutoB!.CopyToAsync(bufferB);

        Assert.Equal([0xA, 0xA], bufferA.ToArray());
        Assert.Equal([0xB, 0xB], bufferB.ToArray());
    }

    [Fact]
    public async Task Documento_di_una_pratica_diversa_non_e_visibile()
    {
        var store = new InMemoryPraticaGenericaStore();
        await store.SaveDocumentContentAsync("tenant-1", "pratica-A", "obis-m", new MemoryStream([0xA]));

        var contenuto = await store.GetDocumentContentAsync("tenant-1", "pratica-B", "obis-m");

        Assert.Null(contenuto);
    }
}
