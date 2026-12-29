using System.Net;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.IntegrationTests.Api;
using Microsoft.Extensions.DependencyInjection;

namespace GECO.CRM.IntegrationTests.Ui;

/// <summary>
/// Verifica che le pagine Blazor si rendano (SSR) senza eccezioni e mostrino i dati attesi.
/// Non è un test end-to-end da browser reale (nessun round-trip OIDC disponibile in test — vedi
/// AuthenticationTests), ma intercetta i bug più comuni: eccezioni in OnInitializedAsync, binding
/// verso proprietà con setter privato, DI mancante.
/// </summary>
public class UiPagesTests : IAsyncLifetime
{
    private CrmWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    public Task InitializeAsync()
    {
        _factory = new CrmWebApplicationFactory();
        _client = _factory.CreateClient();
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        _factory.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Dashboard_Renders_WithStats()
    {
        await SeedContactAsync();

        var response = await _client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Dashboard", html);
        Assert.Contains("Contatti totali", html);
    }

    [Fact]
    public async Task Dashboard_ShowsPipelineFunnelAndRecentActivity_WithRealData()
    {
        var contactId = await SeedContactAsync(company: "Alfafinance", fullName: "Tommaso Verdini", withActivity: true);
        using (var scope = _factory.Services.CreateScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var contact = await repository.GetByIdAsync(contactId);
            contact!.SetStage(Stage.Contattato);
            await unitOfWork.SaveChangesAsync();
        }

        var response = await _client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        // Redesign UI/UX (spec §3.1): la distribuzione pipeline/"Fuori target" è ora in Analytics
        // ("Distribuzione stage pipeline"), non più sulla Dashboard — si verifica invece il KPI e
        // il feed Attività recenti che restano sulla Dashboard.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Contatti totali", html);
        Assert.Contains("Attività recenti", html);
        Assert.Contains("Tommaso Verdini", html); // dall'attività recente
    }

    [Fact]
    public async Task Dashboard_ShowsUpcomingRemindersAndPositiveReplies_WithRealData()
    {
        using var scope = _factory.Services.CreateScope();
        var contactRepository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var reminderRepository = scope.ServiceProvider.GetRequiredService<IReminderRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var contact = Contact.Create("Banca Esempio", "Marco Fontana", "CFO", "credito", ContactSource.LinkedIn);
        contact.RecordReply("Interessati, fissiamo una demo", ActivityOutcome.Positiva);
        await contactRepository.AddAsync(contact);
        // "Da fare oggi" (spec §3.1) mostra solo scaduti+oggi, non l'intera finestra a 7 giorni di
        // Promemoria: la scadenza va oggi perché il promemoria compaia sulla Dashboard.
        await reminderRepository.AddAsync(Reminder.Create(contact.Id, DateTime.UtcNow, "Richiamare per preventivo", "Alessandro"));
        await unitOfWork.SaveChangesAsync();

        var response = await _client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Da fare oggi", html);
        Assert.Contains("Richiamare per preventivo", html);
        Assert.Contains("Attività recenti", html);
        Assert.Contains("Interessati, fissiamo una demo", html);
        Assert.Contains("Marco Fontana", html);
    }

    [Fact]
    public async Task ContactList_Renders_WithSeededContact()
    {
        await SeedContactAsync(company: "Alfafinance", fullName: "Tommaso Verdini");

        var response = await _client.GetAsync("/contacts");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Alfafinance", html);
        Assert.Contains("Tommaso Verdini", html);
    }

    [Fact]
    public async Task ContactList_Renders_WithAdditionalFilters()
    {
        await SeedContactAsync(company: "Alfafinance", fullName: "Tommaso Verdini");

        var response = await _client.GetAsync("/contacts");
        var html = await response.Content.ReadAsStringAsync();

        // Redesign UI/UX (spec §3.2): filtri LinkedIn/Fonte ora sono <select> con opzione "— tutti/e"
        // invece di <label> dedicate; il filtro Owner non è più previsto dallo spec (single-user).
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("LinkedIn — tutti", html);
        Assert.Contains("Fonte — tutte", html);
    }

    [Fact]
    public async Task ContactList_Renders_WithRowActionsMenu()
    {
        // Redesign UI/UX (spec §3.2): l'espansione inline "percorso completo" è stata sostituita dalla
        // pagina Dettaglio contatto con Timeline completa; la lista ora espone un menu riga "⋯".
        await SeedContactAsync(company: "Alfafinance", fullName: "Tommaso Verdini");

        var response = await _client.GetAsync("/contacts");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("geco-dt-menu-trigger", html);
    }

    [Fact]
    public async Task ContactDetail_Renders_WithTimelineAndFields()
    {
        var contactId = await SeedContactAsync(company: "Betacredit", fullName: "Giulio Marini", withActivity: true);

        var response = await _client.GetAsync($"/contacts/{contactId}");
        var html = await response.Content.ReadAsStringAsync();

        // Redesign UI/UX (spec §3.3): il corpo di un evento timeline è espandibile ("Mostra"), quindi
        // il testo della Nota non è nell'HTML iniziale — si verifica invece il titolo evento sempre visibile.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Giulio Marini", html);
        Assert.Contains("Timeline", html);
        Assert.Contains("Nota", html);
    }

    [Fact]
    public async Task ContactDetail_ShowsQuickActions()
    {
        var contactId = await SeedContactAsync(company: "Continuafin", fullName: "Liborio Serra");

        var response = await _client.GetAsync($"/contacts/{contactId}");
        var html = await response.Content.ReadAsStringAsync();

        // Redesign UI/UX (spec §3.3): la barra azioni rapide non ha più una card "Azioni rapide" dedicata
        // (i pulsanti sono nell'header) e "Registra chiamata" è diventato "Fissa call" (terminologia spec).
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Invia email", html);
        Assert.Contains("Fissa call", html);
        Assert.Contains("Marca come Verificata", html);
    }

    [Fact]
    public async Task ContactDetail_UnknownId_ShowsNotFound_NotInfiniteLoading()
    {
        var response = await _client.GetAsync($"/contacts/{Guid.NewGuid()}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Contatto non trovato", html);
    }

    [Fact]
    public async Task SettingsPage_Renders_WithSections()
    {
        // Nuova pagina /impostazioni (spec redesign §3.9), sostituisce il placeholder di F1.
        var response = await _client.GetAsync("/impostazioni");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Mittente", html);
        Assert.Contains("Invii", html);
        Assert.Contains("Aspetto", html);
        Assert.Contains("Sistema", html);
    }

    [Fact]
    public async Task TemplateEditor_Renders_WithSeededTemplate()
    {
        using var scope = _factory.Services.CreateScope();
        var templateRepository = scope.ServiceProvider.GetRequiredService<ITemplateRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var template = EmailTemplate.Create("ricerca-01", "Una domanda su come gestite la cessione del quinto", "<p>Ciao {{FullName}}</p>", "decisori", TemplateVariant.Vertici);
        await templateRepository.AddAsync(template);
        await unitOfWork.SaveChangesAsync();

        var response = await _client.GetAsync("/templates");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("ricerca-01", html);
    }

    [Fact]
    public async Task Analytics_Renders_WithFunnelAndEmailHealth_UsingRealData()
    {
        // Redesign UI/UX (spec §3.7): route rinominata /analitiche → /analytics, sezioni riorganizzate
        // in card (Per template/Per segmento/Per canale/Deliverability) invece delle card precedenti.
        await SeedContactAsync(company: "Continuafin", fullName: "Liborio Serra");

        var response = await _client.GetAsync("/analytics");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Funnel Email", html);
        Assert.Contains("Funnel LinkedIn", html);
        Assert.Contains("Per template", html);
        Assert.Contains("Per segmento", html);
        Assert.Contains("Per canale", html);
        Assert.Contains("Deliverability", html);
        Assert.Contains("Nessun invio ancora eseguito", html); // empty-state onesto, 0 SendJob
        Assert.Contains("Costo per risultato", html);
        Assert.Contains("Nessun costo agente ancora registrato", html); // empty-state onesto, 0 AgentRun
    }

    [Fact]
    public async Task Analytics_ShowsAgentCostBreakdown_ByVertical_WhenAgentRunsExist()
    {
        using var scope = _factory.Services.CreateScope();
        var verticalRepository = scope.ServiceProvider.GetRequiredService<IVerticalRepository>();
        var agentRunRepository = scope.ServiceProvider.GetRequiredService<IAgentRunRepository>();
        var contactRepository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var vertical = Vertical.Create("dogane-cost-test", "Dogane Cost Test");
        await verticalRepository.AddAsync(vertical);

        var contact = Contact.Create("Spedizioni Test", "Mario Rossi", "Ruolo", "seg", ContactSource.RicercaMail);
        contact.AssignToVertical(vertical.Id);
        await contactRepository.AddAsync(contact);

        var run = AgentRun.Create("Sourcing", AgentRole.Sourcer, "manual:test", verticalId: vertical.Id);
        run.Complete("fatto", additionalCostUnits: 20);
        await agentRunRepository.AddAsync(run);
        await unitOfWork.SaveChangesAsync();

        var response = await _client.GetAsync("/analytics");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Costo per risultato", html);
        Assert.Contains("dogane-cost-test", html);
    }

    [Fact]
    public async Task Analytics_ShowsRiskyDomainBadge_WhenMoreThanTwoBouncesOnSameDomain()
    {
        using var scope = _factory.Services.CreateScope();
        var contactRepository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        for (var i = 0; i < 3; i++)
        {
            var contact = Contact.Create("Equa Esempio", $"Prospect {i}", "Ruolo", "seg", ContactSource.RicercaMail);
            contact.UpdateEmail($"prospect{i}@equaesempio.example", EmailSource.PatternDedotto);
            contact.MarkBounced("550 5.1.1 user unknown");
            await contactRepository.AddAsync(contact);
        }
        await unitOfWork.SaveChangesAsync();

        var response = await _client.GetAsync("/analytics");
        var html = await response.Content.ReadAsStringAsync();

        // Redesign UI/UX (spec §3.7): tabella "Deliverability" elenca tutti i domini con bounce,
        // quelli con più di 2 bounce ricevono una chip "A rischio" invece di un box dedicato.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("A rischio", html);
        Assert.Contains("equaesempio.example", html);
    }

    [Fact]
    public async Task CallsPage_Renders_ShowingContactInCallFissataAndOutcomeHistory()
    {
        using var scope = _factory.Services.CreateScope();
        var contactRepository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var toCall = Contact.Create("Continuafin", "Liborio Serra", "AD", "factoring", ContactSource.LinkedIn);
        toCall.ScheduleCall();
        await contactRepository.AddAsync(toCall);

        var resolved = Contact.Create("Prestiesempio", "Stefano Galli", "CFO", "factoring", ContactSource.LinkedIn);
        resolved.RecordCallOutcome(Stage.Vinto, "Confermato interesse, procede con preventivo");
        await contactRepository.AddAsync(resolved);

        await unitOfWork.SaveChangesAsync();

        var response = await _client.GetAsync("/calls");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Da richiamare", html);
        Assert.Contains("Liborio Serra", html);
        Assert.Contains("Storico esiti", html);
        Assert.Contains("Stefano Galli", html);
        Assert.Contains("Confermato interesse, procede con preventivo", html);
    }

    [Fact]
    public async Task PipelinePage_Renders_AsKanbanWithStageColumns()
    {
        // Redesign UI/UX (spec §3.4): /pipeline è ora una vera Kanban drag&drop a colonne di stage
        // (prima era un funnel + tabella "copertura per azienda", entrambi non previsti dallo spec —
        // il funnel per stadio è confluito in Analytics come "Distribuzione stage pipeline").
        await SeedContactAsync(company: "Alfafinance", fullName: "Tommaso Verdini");

        var response = await _client.GetAsync("/pipeline");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("geco-kanban-column", html);
        Assert.Contains("Tommaso Verdini", html);
    }

    [Fact]
    public async Task RemindersPage_Renders_WithOpenReminder_ShowingScadutoBadge()
    {
        using var scope = _factory.Services.CreateScope();
        var contactRepository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var reminderRepository = scope.ServiceProvider.GetRequiredService<IReminderRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var contact = Contact.Create("Deltafin", "Fabio Conti", "VP", "credito", ContactSource.RicercaMail);
        await contactRepository.AddAsync(contact);
        await reminderRepository.AddAsync(Reminder.Create(contact.Id, DateTime.UtcNow.AddDays(-2), "Richiamare urgentemente", "Alessandro"));
        await unitOfWork.SaveChangesAsync();

        var response = await _client.GetAsync("/promemoria");
        var html = await response.Content.ReadAsStringAsync();

        // Redesign UI/UX (spec §3.6): le sezioni sono "Scaduti · Oggi · Prossimi 7 giorni · Più avanti"
        // (non più un badge "Scaduto" per singolo promemoria).
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Richiamare urgentemente", html);
        Assert.Contains("Scaduti", html);
        Assert.Contains("Fabio Conti", html);
    }

    [Fact]
    public async Task OutreachPage_Renders_WithKpiTilesAndSmtpCallout()
    {
        // Nuova pagina unificata /outreach (spec redesign §3.5) — sostituisce concettualmente /sendjobs.
        var response = await _client.GetAsync("/outreach");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Inviate oggi", html);
        Assert.Contains("In coda", html);
        Assert.Contains("Falliti (oggi)", html);
        Assert.Contains("Posta inviata", html);
        Assert.Contains("Coda invii", html);
        Assert.Contains("Bounce", html);
        Assert.Contains("Sequenze", html); // T14.3 — nuovo tab, smoke test letterale del criterio di accettazione
    }

    [Fact]
    public async Task OutreachPage_ShowsDangerBanner_WhenSendingDisabledGlobally()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var guardrailService = scope.ServiceProvider.GetRequiredService<IGuardrailService>();
            await guardrailService.DisableAsync(GuardrailService.GlobalScope, "bounce anomalo di test", "Alessandro");
        }

        var response = await _client.GetAsync("/outreach");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Invii fermi", html);
        Assert.Contains("bounce anomalo di test", html);
    }

    [Fact]
    public async Task SendJobQueue_Renders_WithNoJobs()
    {
        var response = await _client.GetAsync("/sendjobs");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Coda invii", html);
        Assert.Contains("Nessun invio ancora accodato", html);
    }

    [Fact]
    public async Task SendJobQueue_Renders_WithSeededJob_ShowingContactNameNotGuid()
    {
        using var scope = _factory.Services.CreateScope();
        var contactRepository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var queue = scope.ServiceProvider.GetRequiredService<ISendJobQueue>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var contact = Contact.Create("Continuafin", "Liborio Serra", "Amministratore Delegato", "factoring", ContactSource.LinkedIn);
        await contactRepository.AddAsync(contact);
        var job = SendJob.Create(contact.Id, "ricerca-01");
        await queue.EnqueueAsync(job);
        await unitOfWork.SaveChangesAsync();

        var response = await _client.GetAsync("/sendjobs");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Liborio Serra", html);
        Assert.Contains("ricerca-01", html);
        Assert.Contains("InCoda", html);
    }

    [Fact]
    public async Task VerticaliPage_Renders_WithSeededVertical()
    {
        using var scope = _factory.Services.CreateScope();
        var verticalRepository = scope.ServiceProvider.GetRequiredService<IVerticalRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var vertical = Vertical.Create("dogane", "Dogane");
        await verticalRepository.AddAsync(vertical);
        await unitOfWork.SaveChangesAsync();

        var response = await _client.GetAsync("/verticali");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Dogane", html);
        Assert.Contains("dogane", html);
    }

    [Fact]
    public async Task VerticaliPage_Renders_EmptyState_WithNoVerticals()
    {
        var response = await _client.GetAsync("/verticali");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Nessun verticale", html);
    }

    [Fact]
    public async Task AziendePage_Renders_WithSeededAzienda()
    {
        using var scope = _factory.Services.CreateScope();
        var verticalRepository = scope.ServiceProvider.GetRequiredService<IVerticalRepository>();
        var aziendaRepository = scope.ServiceProvider.GetRequiredService<IAziendaRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var vertical = Vertical.Create("dogane", "Dogane");
        await verticalRepository.AddAsync(vertical);
        var azienda = Azienda.Create(vertical.Id, "Spedizioni Adriatiche", "LinkedIn", city: "Ancona");
        await aziendaRepository.AddAsync(azienda);
        await unitOfWork.SaveChangesAsync();

        var response = await _client.GetAsync("/aziende");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Spedizioni Adriatiche", html);
        Assert.Contains("Ancona", html);
    }

    [Fact]
    public async Task AziendePage_Renders_EmptyState_WithNoAziende()
    {
        var response = await _client.GetAsync("/aziende");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Nessuna azienda", html);
    }

    [Fact]
    public async Task AuditPage_Renders_EmptyState_WithNoRuns()
    {
        var response = await _client.GetAsync("/audit");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Nessun run", html);
    }

    [Fact]
    public async Task AuditPage_Renders_WithSeededRun()
    {
        using var scope = _factory.Services.CreateScope();
        var runRepository = scope.ServiceProvider.GetRequiredService<IAgentRunRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var run = AgentRun.Create("Sourcing", AgentRole.Sourcer, "manual:test");
        await runRepository.AddAsync(run);
        await unitOfWork.SaveChangesAsync();

        var response = await _client.GetAsync("/audit");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Sourcing", html);
        Assert.Contains("Sourcer", html);
    }

    [Fact]
    public async Task AuditRunDetail_Renders_WithThreeDecisions_InOrder()
    {
        Guid runId;
        using (var scope = _factory.Services.CreateScope())
        {
            var runRepository = scope.ServiceProvider.GetRequiredService<IAgentRunRepository>();
            var decisionRepository = scope.ServiceProvider.GetRequiredService<IAgentDecisionRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var run = AgentRun.Create("Outreach", AgentRole.Writer, "manual:test");
            await runRepository.AddAsync(run);
            await unitOfWork.SaveChangesAsync();
            runId = run.Id;

            for (var i = 1; i <= 3; i++)
            {
                await decisionRepository.AppendAsync(new PendingAgentDecision(
                    run.Id, i, DecisionType.PickAngle, $"Azienda:{Guid.NewGuid()}", $"angolo-{i}",
                    "Applied", $"motivo numero {i}", 0.5, "none"));
            }
        }

        var response = await _client.GetAsync($"/audit/{runId}");
        var html = await response.Content.ReadAsStringAsync();

        // Il corpo (Reasoning) di ogni decisione è dietro un toggle di espansione (spec §10.4 punto 2,
        // "sequenza delle decisioni con espansione") — non è nell'HTML del primo render, si verifica
        // invece l'intestazione sempre visibile di ciascuna decisione (DecisionType/Chosen).
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Decisioni (3)", html);
        Assert.Contains("angolo-1", html);
        Assert.Contains("angolo-2", html);
        Assert.Contains("angolo-3", html);
        // In ordine di SequenceNumber: la prima decisione compare prima della terza nell'HTML.
        Assert.True(html.IndexOf("angolo-1", StringComparison.Ordinal) < html.IndexOf("angolo-3", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AuditRunDetail_UnknownId_ShowsNotFound()
    {
        var response = await _client.GetAsync($"/audit/{Guid.NewGuid()}");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Run non trovato", html);
    }

    [Fact]
    public async Task CalibrationPage_Renders_WithNoPredictions_ShowingEmptyState()
    {
        var response = await _client.GetAsync("/audit/calibrazione");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Nessun campione risolto", html);
    }

    [Fact]
    public async Task ContactDetail_Renders_WithPercheTabAvailable()
    {
        var contactId = await SeedContactAsync(company: "Continuafin", fullName: "Liborio Serra");

        var response = await _client.GetAsync($"/contacts/{contactId}");
        var html = await response.Content.ReadAsStringAsync();

        // "é" esce dall'encoder HTML di default come entità numerica, non come carattere letterale
        // — si verifica il prefisso ASCII, sufficiente a distinguere il tab dal resto della pagina.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Perch", html);
    }

    [Fact]
    public async Task SettingsPage_Renders_WithIntegrityCheckSection()
    {
        var response = await _client.GetAsync("/impostazioni");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Integrità audit trail", html);
    }

    private async Task<Guid> SeedContactAsync(string company = "TestCo", string fullName = "Mario Rossi", bool withActivity = false)
    {
        using var scope = _factory.Services.CreateScope();
        var contactRepository = scope.ServiceProvider.GetRequiredService<IContactRepository>();
        var activityService = scope.ServiceProvider.GetRequiredService<IActivityService>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var contact = Contact.Create(company, fullName, "Ruolo", "segmento", ContactSource.RicercaMail);
        await contactRepository.AddAsync(contact);
        await unitOfWork.SaveChangesAsync();

        if (withActivity)
        {
            await activityService.AddActivityAsync(contact.Id, ActivityType.Nota, ActivityChannel.Manuale, ActivityActor.Utente, "Nota di test");
            await unitOfWork.SaveChangesAsync();
        }

        return contact.Id;
    }
}
