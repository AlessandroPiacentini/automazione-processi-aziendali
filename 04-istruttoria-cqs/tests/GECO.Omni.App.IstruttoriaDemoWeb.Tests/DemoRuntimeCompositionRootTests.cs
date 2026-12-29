using GECO.Omni.App.IstruttoriaDemoWeb.Demo;
using GECO.Omni.Istruttoria;
using GECO.Omni.Istruttoria.Core.Definizioni;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GECO.Omni.App.IstruttoriaDemoWeb.Tests;

/// <summary>
/// F2.11: bug reale trovato dal vivo, non da un test automatico — <c>DemoRuntime.BuildServices</c>
/// registrava <c>QuotaCedibileCalculator</c> (la classe concreta) invece di
/// <c>IQuotaCedibileCalculator</c> (l'interfaccia richiesta dal costruttore di
/// <c>QuotaCedibileCalcoloDominio</c>): <c>"Unable to resolve service for type
/// 'IQuotaCedibileCalculator'"</c>, mai visto prima perché nessun test automatico
/// (<c>Category!=Integration</c>) costruisce davvero questo <c>ServiceProvider</c> — i test di F2.8/F2.9
/// erano tutti unitari sul meccanismo del registro, mai sulla composition root reale dell'host, e il
/// test di misura reale di F2.5/F2.6 costruiva <c>QuotaCedibileCalcoloDominio</c> con <c>new</c>,
/// bypassando questa classe. Questo test chiude quel buco: costruisce il <c>ServiceProvider</c> vero,
/// zero LLM (nessuna chiamata di rete avviene solo costruendo il container).
/// </summary>
public class DemoRuntimeCompositionRootTests
{
    [Fact]
    public async Task BuildServices_risolve_il_registro_dei_calcolatori_senza_lanciare()
    {
        var repoRoot = RepoRoot();
        var opts = new DemoOptions();
        var store = new FileSystemDefinizioneStore(
            System.IO.Path.Combine(repoRoot, opts.PercorsoDefinizioni), repoRoot,
            System.IO.Path.Combine(repoRoot, opts.PercorsoCatalogo),
            System.IO.Path.Combine(repoRoot, opts.PercorsoPolicy));
        var definizione = await store.OttieniAsync("cqs") ?? throw new InvalidOperationException("cqs.yaml non caricabile.");

        // BuildServices non fa mai una chiamata di rete per costruire il ServiceProvider — la chiave
        // serve solo se/quando un tool la usa davvero (mai qui). Nessuna chiave reale necessaria.
        await using var services = DemoRuntime.BuildServices(opts, apiKey: "chiave-finta-mai-usata", repoRoot, definizione);

        var calcolatori = services.GetRequiredService<IReadOnlyDictionary<string, ICalcoloDominio>>();
        Assert.NotEmpty(calcolatori);
        Assert.Contains(calcolatori.Values, c => c is GECO.Omni.Cqs.Core.QuotaCedibileCalcoloDominio);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "rubrics")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Impossibile trovare la radice del repo.");
    }
}
