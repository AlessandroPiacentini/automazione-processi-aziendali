using Microsoft.Playwright;
using Xunit;

namespace GECO.Omni.Cqs.Server.PlaywrightTests;

/// <summary>
/// Percorso principale dell'interfaccia dell'operatore (F3.11, criterio di accettazione: "un test
/// Playwright per il percorso principale") — browser Chromium REALE contro l'host reale
/// (<see cref="ServerProcessFixture"/>), non una simulazione. Login → creazione pratica → la pratica
/// compare nell'elenco. Non arriva all'estrazione/esito/correzione/decisione: questo processo
/// standalone non ha un estrattore da ground truth né una chiave LLM reale (dichiarato in
/// <see cref="ServerProcessFixture"/>) — quel percorso, END TO END con dati reali del corpus, è
/// provato dal percorso di verifica MANUALE con schermate (stesso criterio di accettazione,
/// <c>strumenti-temp/rapporto-F3.11.md</c>), che questo test automatico non duplica.
/// </summary>
public sealed class PercorsoOperatoreTests : IAsyncLifetime
{
    private readonly ServerProcessFixture _server = new();
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public async Task InitializeAsync()
    {
        await _server.InitializeAsync();
        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
    }

    public async Task DisposeAsync()
    {
        if (_browser is not null) await _browser.DisposeAsync();
        _playwright?.Dispose();
        await _server.DisposeAsync();
    }

    [Fact]
    public async Task Login_e_creazione_pratica_appare_nellelenco()
    {
        var pagina = await _browser!.NewPageAsync();

        await pagina.GotoAsync(_server.BaseUrl + "/");
        await pagina.GetByLabel("Nome utente").FillAsync(ServerProcessFixture.Utente);
        await pagina.GetByLabel("Password").FillAsync(ServerProcessFixture.Password);
        await pagina.GetByRole(AriaRole.Button, new() { Name = "Accedi" }).ClickAsync();

        // Login riuscito: la vista pratiche appare, con la sessione nell'intestazione (stesso
        // controllo che un operatore reale farebbe leggendo lo schermo).
        await Assertions.Expect(pagina.GetByText(ServerProcessFixture.Utente + " ·")).ToBeVisibleAsync();
        await Assertions.Expect(pagina.GetByRole(AriaRole.Heading, new() { Name = "Nuova pratica" })).ToBeVisibleAsync();

        var riferimento = $"playwright-{Guid.NewGuid():N}"[..24];
        await pagina.GetByLabel("Variante (vuoto = dedotta)").FillAsync("dipendente-privato");
        await pagina.GetByLabel("Riferimento esterno").FillAsync(riferimento);
        await pagina.GetByRole(AriaRole.Button, new() { Name = "Crea" }).ClickAsync();

        // La pratica appena creata compare nella tabella — round-trip reale: browser → fetch →
        // /api/v1/pratiche (POST) → persistenza EF Core/SQLite → /api/v1/pratiche (GET, ricaricato
        // dall'app dopo la creazione) → resa nella tabella.
        await Assertions.Expect(pagina.GetByRole(AriaRole.Cell, new() { Name = riferimento })).ToBeVisibleAsync();

        // La creazione apre automaticamente il pannello di dettaglio (app.js, btnCreaPratica: apre
        // apriPratica(pratica.id) subito dopo la POST) — stato "bozza": creata, nessun documento
        // ancora caricato. Lo stesso percorso, con dati reali del corpus fino a decisione e registro,
        // è quello che il percorso di verifica manuale documenta con schermate.
        await Assertions.Expect(pagina.Locator("#dettaglioPraticaStato")).ToHaveTextAsync("bozza");
    }
}
