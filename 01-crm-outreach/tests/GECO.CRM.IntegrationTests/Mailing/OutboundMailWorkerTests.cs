using System.Net;
using System.Net.Sockets;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Guardrails;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using GECO.CRM.Worker.Mailing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmtpServer;
using SmtpServer.ComponentModel;

namespace GECO.CRM.IntegrationTests.Mailing;

/// <summary>
/// Copre T4.1: dry-run non tocca la coda; con un SMTP di test (in-process, non un servizio esterno)
/// un invio reale registra Activity/Stage sul contatto e marca il SendJob come Inviata; il tetto
/// giornaliero limita quanti job vengono presi in un giro.
/// </summary>
public class OutboundMailWorkerTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private IContactRepository _contactRepository = null!;
    private ITemplateRepository _templateRepository = null!;
    private ISendJobQueue _queue = null!;
    private IUnitOfWork _unitOfWork = null!;
    private IVerticalRepository _verticalRepository = null!;
    private IGuardrailService _guardrailService = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _contactRepository = new ContactRepository(_dbContext);
        _templateRepository = new TemplateRepository(_dbContext);
        _queue = new SendJobQueue(_dbContext);
        _unitOfWork = new UnitOfWork(_dbContext);
        _verticalRepository = new VerticalRepository(_dbContext);
        _guardrailService = new GuardrailService(_dbContext, _verticalRepository, new ConfigurationBuilder().Build());
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task DryRun_ProcessesQueueWithoutSendingOrMutatingState()
    {
        var contact = await SeedContactAsync();
        await SeedTemplateAsync();
        var job = SendJob.Create(contact.Id, "ricerca-01");
        await _queue.EnqueueAsync(job);
        await _unitOfWork.SaveChangesAsync();

        var worker = BuildWorker(dryRun: true, smtpPort: GetFreeTcpPort(), imapPort: GetFreeTcpPort());
        await worker.ProcessQueueAsync(CancellationToken.None);

        Assert.Equal(SendStatus.InCoda, await JobStatusAsync(job.Id));
        var reloadedContact = await _contactRepository.GetByIdAsync(contact.Id, includeActivities: true);
        Assert.Empty(reloadedContact!.Activities);
    }

    [Fact]
    public async Task RealSend_ToTestSmtpServer_UpdatesContactAndJob()
    {
        var contact = await SeedContactAsync();
        await SeedTemplateAsync();
        var job = SendJob.Create(contact.Id, "ricerca-01");
        await _queue.EnqueueAsync(job);
        await _unitOfWork.SaveChangesAsync();

        var smtpPort = GetFreeTcpPort();
        var messageStore = new CapturingMessageStore();
        using var smtpServerCts = new CancellationTokenSource();
        var endpoint = new EndpointDefinitionBuilder()
            .Endpoint(new IPEndPoint(IPAddress.Loopback, smtpPort))
            .AllowUnsecureAuthentication(true)
            .Build();
        var smtpServerOptions = new SmtpServerOptionsBuilder()
            .ServerName("localhost")
            .Endpoint(endpoint)
            .Build();
        var smtpServiceProvider = new SmtpServer.ComponentModel.ServiceProvider();
        smtpServiceProvider.Add(messageStore);
        smtpServiceProvider.Add(new AcceptAllAuthenticator());
        var smtpServer = new SmtpServer.SmtpServer(smtpServerOptions, smtpServiceProvider);
        var smtpServerTask = smtpServer.StartAsync(smtpServerCts.Token);
        // smtpServer.StartAsync() non garantisce che il listener sia già in bind/accept quando ritorna:
        // se il Worker tenta la connessione un istante troppo presto, SmtpMailer.ConnectAsync lancia
        // fuori dal try/catch per-job in OutboundMailWorker.ProcessQueueAsync, l'eccezione risale a
        // ExecuteAsync e il prossimo tentativo scatta solo dopo l'intero TickIntervalSeconds (300s qui) —
        // ben oltre qualsiasi timeout di test. Verificare con una connessione di prova che il listener
        // accetti davvero prima di avviare il Worker elimina la corsa (osservata realmente come flaky
        // sotto carico, quando l'intera suite gira in parallelo).
        await WaitForListenerAsync(smtpPort);

        try
        {
            var worker = BuildWorker(dryRun: false, smtpPort: smtpPort, imapPort: GetFreeTcpPort());
            await worker.ProcessQueueAsync(CancellationToken.None);

            Assert.Equal(SendStatus.Inviata, await JobStatusAsync(job.Id));
            Assert.Single(messageStore.Messages);
            var sent = messageStore.Messages.Single();
            Assert.Equal(contact.Email, sent.To.Mailboxes.Single().Address);
            Assert.Equal("Una domanda per Alfafinance", sent.Subject);

            var reloadedContact = await _contactRepository.GetByIdAsync(contact.Id, includeActivities: true);
            Assert.Equal(Stage.Contattato, reloadedContact!.Stage);
            Assert.Contains(reloadedContact.Activities, a => a.Type == ActivityType.EmailInviata);
        }
        finally
        {
            await smtpServerCts.CancelAsync();
            try { await smtpServerTask; } catch (OperationCanceledException) { }
        }
    }

    /// <summary>T14.2 punto 4 — il PRIMO invio reale (quello che porta Nuovo→Contattato) su un contatto di un verticale con sequenza attiva apre un'iscrizione con CurrentStep=1 già consumato.</summary>
    [Fact]
    public async Task RealSend_FirstEmailToContactInVerticalWithActiveSequence_AutoEnrolls()
    {
        var vertical = Vertical.Create("dogane", "Dogane");
        await _verticalRepository.AddAsync(vertical);
        await _unitOfWork.SaveChangesAsync();

        var sequenceRepository = new SequenceRepository(_dbContext);
        var sequence = Sequence.Create(vertical.Id, "dogane-standard", "Dogane standard");
        sequence.AddStep(1, 0, "ricerca-01", SequenceChannel.Email, StepCondition.Sempre);
        sequence.AddStep(2, 4, "dogane-follow-up-4gg", SequenceChannel.Email, StepCondition.NoReply);
        sequence.Activate();
        await sequenceRepository.AddAsync(sequence);
        await _unitOfWork.SaveChangesAsync();

        var contact = await SeedContactAsync();
        contact.AssignToVertical(vertical.Id);
        await _unitOfWork.SaveChangesAsync();
        await SeedTemplateAsync();
        var job = SendJob.Create(contact.Id, "ricerca-01");
        await _queue.EnqueueAsync(job);
        await _unitOfWork.SaveChangesAsync();

        var (cts, serverTask, _, smtpPort) = await StartTestSmtpServerAsync();
        try
        {
            var worker = BuildWorker(dryRun: false, smtpPort: smtpPort, imapPort: GetFreeTcpPort());
            await worker.ProcessQueueAsync(CancellationToken.None);

            Assert.Equal(SendStatus.Inviata, await JobStatusAsync(job.Id));

            var enrollment = await sequenceRepository.GetActiveEnrollmentForContactAsync(contact.Id);
            Assert.NotNull(enrollment);
            Assert.Equal(1, enrollment!.CurrentStep);
            Assert.NotNull(enrollment.NextStepDueAt);
            Assert.InRange(enrollment.NextStepDueAt!.Value, DateTime.UtcNow.AddDays(4).AddMinutes(-1), DateTime.UtcNow.AddDays(4).AddMinutes(1));
        }
        finally
        {
            await StopTestSmtpServerAsync(cts, serverTask);
        }
    }

    [Fact]
    public async Task GuardrailDisabledGlobally_WorkerDoesNotSend_JobStaysInCoda()
    {
        var contact = await SeedContactAsync();
        await SeedTemplateAsync();
        var job = SendJob.Create(contact.Id, "ricerca-01");
        await _queue.EnqueueAsync(job);
        await _unitOfWork.SaveChangesAsync();

        await _guardrailService.DisableAsync(GuardrailService.GlobalScope, "kill switch di test", "test");

        var (cts, serverTask, messageStore, smtpPort) = await StartTestSmtpServerAsync();
        try
        {
            var worker = BuildWorker(dryRun: false, smtpPort: smtpPort, imapPort: GetFreeTcpPort());
            await worker.ProcessQueueAsync(CancellationToken.None);

            Assert.Equal(SendStatus.InCoda, await JobStatusAsync(job.Id));
            Assert.Empty(messageStore.Messages);
        }
        finally
        {
            await StopTestSmtpServerAsync(cts, serverTask);
        }
    }

    [Fact]
    public async Task GuardrailDisabledMidCycle_SubsequentSendsDoNotStart()
    {
        var contact1 = await SeedContactAsync("uno@example-test.invalid");
        var contact2 = await SeedContactAsync("due@example-test.invalid");
        await SeedTemplateAsync();
        var job1 = SendJob.Create(contact1.Id, "ricerca-01");
        var job2 = SendJob.Create(contact2.Id, "ricerca-01");
        await _queue.EnqueueAsync(job1);
        await _queue.EnqueueAsync(job2);
        await _unitOfWork.SaveChangesAsync();

        var (cts, serverTask, messageStore, smtpPort) = await StartTestSmtpServerAsync();
        try
        {
            // Delay abbastanza lungo da lasciare una finestra reale per disabilitare tra un invio e l'altro.
            var worker = BuildWorker(dryRun: false, smtpPort: smtpPort, imapPort: GetFreeTcpPort(), minDelayMs: 3000, maxDelayMs: 3500);
            await worker.StartAsync(CancellationToken.None);
            try
            {
                var deadline = DateTime.UtcNow.AddSeconds(20);
                while (DateTime.UtcNow < deadline && await JobStatusAsync(job1.Id) != SendStatus.Inviata)
                {
                    await Task.Delay(20);
                }
                Assert.Equal(SendStatus.Inviata, await JobStatusAsync(job1.Id));

                // Disabilitato appena il primo invio è confermato, mentre il Worker è ancora dentro il
                // delay prima del secondo — esattamente il "a metà ciclo" del criterio di accettazione.
                await _guardrailService.DisableAsync(GuardrailService.GlobalScope, "disabilitato a metà ciclo", "test");

                await Task.Delay(4500); // oltre il delay massimo: se il secondo invio dovesse partire, sarebbe già successo
            }
            finally
            {
                await worker.StopAsync(CancellationToken.None);
            }

            Assert.Equal(SendStatus.InCoda, await JobStatusAsync(job2.Id));
            Assert.Single(messageStore.Messages);
        }
        finally
        {
            await StopTestSmtpServerAsync(cts, serverTask);
        }
    }

    [Fact]
    public async Task GuardrailDisabledForOneVertical_StopsOnlyThatVertical()
    {
        var dogane = Vertical.Create("dogane", "Dogane");
        var cqs = Vertical.Create("cqs", "CQS");
        await _verticalRepository.AddAsync(dogane);
        await _verticalRepository.AddAsync(cqs);
        await _unitOfWork.SaveChangesAsync();

        var stoppedContact = await SeedContactAsync("fermato@example-test.invalid");
        stoppedContact.AssignToVertical(dogane.Id);
        var runningContact = await SeedContactAsync("in-corso@example-test.invalid");
        runningContact.AssignToVertical(cqs.Id);
        await SeedTemplateAsync();
        await _unitOfWork.SaveChangesAsync();

        var stoppedJob = SendJob.Create(stoppedContact.Id, "ricerca-01");
        var runningJob = SendJob.Create(runningContact.Id, "ricerca-01");
        await _queue.EnqueueAsync(stoppedJob);
        await _queue.EnqueueAsync(runningJob);
        await _unitOfWork.SaveChangesAsync();

        await _guardrailService.DisableAsync(GuardrailService.VerticalScope("dogane"), "solo dogane fermo", "test");

        var (cts, serverTask, messageStore, smtpPort) = await StartTestSmtpServerAsync();
        try
        {
            var worker = BuildWorker(dryRun: false, smtpPort: smtpPort, imapPort: GetFreeTcpPort());
            // Chiamata diretta invece di StartAsync+polling (stesso fix di Hard Rule #19, T12.3): un
            // solo giro basta qui, non serve il ciclo di vita di BackgroundService.
            await worker.ProcessQueueAsync(CancellationToken.None);

            Assert.Equal(SendStatus.InCoda, await JobStatusAsync(stoppedJob.Id));
            Assert.Equal(SendStatus.Inviata, await JobStatusAsync(runningJob.Id));
            Assert.Single(messageStore.Messages);
        }
        finally
        {
            await StopTestSmtpServerAsync(cts, serverTask);
        }
    }

    [Fact]
    public async Task EnvVarSendingDisabled_OverridesEnabledDbState()
    {
        var contact = await SeedContactAsync();
        await SeedTemplateAsync();
        var job = SendJob.Create(contact.Id, "ricerca-01");
        await _queue.EnqueueAsync(job);
        await _unitOfWork.SaveChangesAsync();

        // Stato DB esplicitamente abilitato (mai disabilitato) — solo la env var deve bloccare.
        Assert.True(await _guardrailService.IsSendingEnabledAsync(null));

        var (cts, serverTask, messageStore, smtpPort) = await StartTestSmtpServerAsync();
        try
        {
            var worker = BuildWorker(
                dryRun: false, smtpPort: smtpPort, imapPort: GetFreeTcpPort(),
                configOverrides: new Dictionary<string, string?> { ["CRM_SENDING_DISABLED"] = "true" });
            await worker.ProcessQueueAsync(CancellationToken.None);

            Assert.Equal(SendStatus.InCoda, await JobStatusAsync(job.Id));
            Assert.Empty(messageStore.Messages);
        }
        finally
        {
            await StopTestSmtpServerAsync(cts, serverTask);
        }
    }

    // I criteri di accettazione end-to-end di T12.2 (cap dominio, esclusione CallFissata) sono in
    // OutboundMailWorkerGuardrailTests.cs — spostati lì (2026-08-20) perché qui, dopo diversi test
    // con handshake SMTP reale, erano intermittenti per contesa del thread pool anche con timeout
    // molto larghi (fino a 30s); in isolamento e via unit test passavano sempre, quindi non un bug di
    // logica — un problema di vicinato con questi test pesanti nella stessa classe.

    [Fact]
    public async Task DailyCap_LimitsHowManyPendingJobsAreConsidered()
    {
        var aBitInThePast = DateTime.UtcNow.AddMinutes(-1); // margine per evitare corse sul confine ScheduledAt<=UtcNow
        var sentEarlierToday = 24;
        for (var i = 0; i < sentEarlierToday; i++)
        {
            var alreadySentJob = SendJob.Create(Guid.NewGuid(), "ricerca-01", aBitInThePast);
            alreadySentJob.MarkSent();
            await _queue.EnqueueAsync(alreadySentJob);
        }
        await _unitOfWork.SaveChangesAsync();

        var count = await _queue.CountSentSinceAsync(DateTime.UtcNow.Date);
        Assert.Equal(sentEarlierToday, count);

        var dailyCap = 25;
        var remainingCapacity = dailyCap - count;
        Assert.Equal(1, remainingCapacity);

        for (var i = 0; i < 5; i++)
        {
            var pendingJob = SendJob.Create(Guid.NewGuid(), "ricerca-01", aBitInThePast);
            await _queue.EnqueueAsync(pendingJob);
        }
        await _unitOfWork.SaveChangesAsync();

        var jobsToProcess = await _queue.GetPendingAsync(remainingCapacity);
        Assert.Single(jobsToProcess); // il cap limita a 1, anche se 5 job sono in coda
    }

    private OutboundMailWorker BuildWorker(
        bool dryRun, int smtpPort, int imapPort, Dictionary<string, string?>? configOverrides = null,
        int minDelayMs = 10, int maxDelayMs = 20)
    {
        var services = new ServiceCollection();
        services.AddDbContext<CrmDbContext>(o => o.UseSqlite(_connection));
        services.AddCrmRepositories();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(configOverrides ?? []).Build());
        services.Configure<SmtpOptions>(o =>
        {
            o.Host = "127.0.0.1";
            o.Port = smtpPort;
            o.UseStartTls = false;
            o.User = "test";
            o.Password = "test";
            o.FromAddress = "outreach@example.com";
            o.FromName = "Nome Cognome";
            o.ReplyToAddress = "outreach@example.com";
        });
        services.Configure<ImapOptions>(o =>
        {
            // Nessun server IMAP in ascolto: SmtpMailer deve degradare con un warning, non bloccare l'invio.
            o.Host = "127.0.0.1";
            o.Port = imapPort;
            o.User = "test";
            o.Password = "test";
        });
        services.AddScoped<SmtpMailer>();
        services.AddLogging(b => b.AddConsole().SetMinimumLevel(LogLevel.Warning));

        var provider = services.BuildServiceProvider();

        var workerOptions = Options.Create(new OutboundWorkerOptions
        {
            DryRun = dryRun,
            DailyCap = 25,
            MinDelayMs = minDelayMs,
            MaxDelayMs = maxDelayMs,
            TickIntervalSeconds = 300,
            LogoPath = null,
            // Guard-rail G5 (T12.2) spalancato di default: questi test girano a un'ora/giorno reale
            // qualsiasi (CI, sviluppo locale) e non devono dipendere da quando vengono eseguiti — solo
            // i test che verificano esplicitamente un guard-rail lo restringono di proposito.
            QuietHoursStart = 0,
            QuietHoursEnd = 24,
            SendOnWeekends = true
        });

        return new OutboundMailWorker(provider.GetRequiredService<IServiceScopeFactory>(), workerOptions, provider.GetRequiredService<ILogger<OutboundMailWorker>>());
    }


    private async Task<SendStatus> JobStatusAsync(Guid jobId)
    {
        _dbContext.ChangeTracker.Clear();
        var job = await _dbContext.SendJobs.SingleAsync(j => j.Id == jobId);
        return job.Status;
    }

    // EmailStatus.Verificata di default: questi test esercitano kill switch/cap/quiet-hours (T12.1/
    // T12.2), non il gate email G7 (T12.3) — i test dedicati a quello impostano EmailStatus loro stessi.
    private async Task<Contact> SeedContactAsync(string email = "tommaso.verdini@example-test.invalid", EmailStatus emailStatus = EmailStatus.Verificata)
    {
        var contact = Contact.Create("Alfafinance", "Tommaso Verdini", "Responsabile AML e Compliance", "factoring", ContactSource.LinkedIn);
        contact.UpdateEmail(email, EmailSource.Manuale);
        contact.SetEmailStatus(emailStatus);
        await _contactRepository.AddAsync(contact);
        await _unitOfWork.SaveChangesAsync();
        return contact;
    }

    /// <summary>Stesso pattern SMTP di test di <see cref="RealSend_ToTestSmtpServer_UpdatesContactAndJob"/>, fattorizzato per i test del kill switch (T12.1) che ne hanno bisogno più volte.</summary>
    private static async Task<(CancellationTokenSource Cts, Task ServerTask, CapturingMessageStore Store, int Port)> StartTestSmtpServerAsync()
    {
        var smtpPort = GetFreeTcpPort();
        var messageStore = new CapturingMessageStore();
        var cts = new CancellationTokenSource();
        var endpoint = new EndpointDefinitionBuilder()
            .Endpoint(new IPEndPoint(IPAddress.Loopback, smtpPort))
            .AllowUnsecureAuthentication(true)
            .Build();
        var smtpServerOptions = new SmtpServerOptionsBuilder().ServerName("localhost").Endpoint(endpoint).Build();
        var smtpServiceProvider = new SmtpServer.ComponentModel.ServiceProvider();
        smtpServiceProvider.Add(messageStore);
        smtpServiceProvider.Add(new AcceptAllAuthenticator());
        var smtpServer = new SmtpServer.SmtpServer(smtpServerOptions, smtpServiceProvider);
        var serverTask = smtpServer.StartAsync(cts.Token);
        await WaitForListenerAsync(smtpPort);
        return (cts, serverTask, messageStore, smtpPort);
    }

    private static async Task StopTestSmtpServerAsync(CancellationTokenSource cts, Task serverTask)
    {
        await cts.CancelAsync();
        try { await serverTask; } catch (OperationCanceledException) { }
    }

    private async Task SeedTemplateAsync()
    {
        var template = EmailTemplate.Create(
            "ricerca-01",
            "Una domanda per {{Company}}",
            "<p>{{Saluto}}</p><p>Scrivo a {{FullName}}.</p>",
            "decisori",
            TemplateVariant.Vertici);
        await _templateRepository.AddAsync(template);
        await _unitOfWork.SaveChangesAsync();
    }

    private static async Task WaitForListenerAsync(int port, int timeoutSeconds = 5)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var probe = new TcpClient();
                await probe.ConnectAsync(IPAddress.Loopback, port);
                return;
            }
            catch (SocketException)
            {
                await Task.Delay(20);
            }
        }

        throw new TimeoutException($"Il listener SMTP di test su porta {port} non ha accettato connessioni entro {timeoutSeconds}s.");
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
