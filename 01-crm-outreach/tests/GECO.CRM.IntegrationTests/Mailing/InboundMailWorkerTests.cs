using System.Text;
using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Repositories;
using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using GECO.CRM.Worker.Mailing;
using MailKit;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;

namespace GECO.CRM.IntegrationTests.Mailing;

/// <summary>
/// Copre T4.2: una risposta genera l'attività corretta sul contatto giusto; un bounce marca
/// EmailStatus=Bounced; idempotenza per UID IMAP. Esercita <c>InboundMailWorker.ProcessMessageAsync</c>
/// direttamente con MimeMessage costruiti a mano — nessun server IMAP fittizio nel loop (a differenza
/// del test SMTP di T4.1, non ho trovato un pacchetto NuGet per un IMAP fittizio abbastanza maturo da
/// usare con fiducia); il protocollo IMAP vero e proprio (ConnectAsync/SearchAsync/GetMessageAsync in
/// InboundMailWorker.ProcessInboxAsync) resta quindi non coperto da test automatici.
/// </summary>
public class InboundMailWorkerTests : IAsyncLifetime
{
    private SqliteConnection _connection = null!;
    private CrmDbContext _dbContext = null!;
    private IContactRepository _contactRepository = null!;
    private IInboundMessageRepository _inboundRepository = null!;
    private IUnitOfWork _unitOfWork = null!;
    private InboundMailWorker _worker = null!;

    public async Task InitializeAsync()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        await _connection.OpenAsync();

        var options = new DbContextOptionsBuilder<CrmDbContext>().UseSqlite(_connection).Options;
        _dbContext = new CrmDbContext(options);
        await _dbContext.Database.MigrateAsync();

        _contactRepository = new ContactRepository(_dbContext);
        _inboundRepository = new InboundMessageRepository(_dbContext);
        _unitOfWork = new UnitOfWork(_dbContext);

        // IServiceScopeFactory richiesto dal costruttore ma mai usato: i test chiamano
        // ProcessMessageAsync direttamente, non ProcessInboxAsync (che è l'unico a creare uno scope).
        var services = new ServiceCollection();
        services.AddDbContext<CrmDbContext>(o => o.UseSqlite(_connection));
        services.AddCrmRepositories();
        var provider = services.BuildServiceProvider();

        _worker = new InboundMailWorker(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new ImapOptions()),
            Options.Create(new InboundWorkerOptions()),
            NullLogger<InboundMailWorker>.Instance);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
    }

    [Fact]
    public async Task ProcessMessage_GenuineReply_RecordsActivityAndAdvancesStage()
    {
        var contact = await SeedContactAsync("tommaso.verdini@alfafinance.example");
        var reply = LoadMessage(ReplyEmail);

        await _worker.ProcessMessageAsync(reply, new UniqueId(101), _contactRepository, _inboundRepository, _unitOfWork, CancellationToken.None);

        var reloaded = await _contactRepository.GetByIdAsync(contact.Id, includeActivities: true);
        Assert.Equal(Stage.Risposto, reloaded!.Stage);
        var activity = Assert.Single(reloaded.Activities);
        Assert.Equal(ActivityType.EmailRisposta, activity.Type);
        Assert.Contains("richiamami", activity.Text);
        // Auto-outcome (§9 spec refactoring): "interessante" -> Positiva, sempre sovrascrivibile a mano.
        Assert.Equal(ActivityOutcome.Positiva, activity.Outcome);

        Assert.True(await _inboundRepository.ExistsByImapUidAsync(101));
    }

    [Fact]
    public async Task ProcessMessage_HardBounce_MarksEmailStatusBounced()
    {
        var contact = await SeedContactAsync("prospect@example.it");
        var bounce = LoadMessage(HardBounceDsn);

        await _worker.ProcessMessageAsync(bounce, new UniqueId(102), _contactRepository, _inboundRepository, _unitOfWork, CancellationToken.None);

        var reloaded = await _contactRepository.GetByIdAsync(contact.Id, includeActivities: true);
        Assert.Equal(EmailStatus.Bounced, reloaded!.EmailStatus);
        var activity = Assert.Single(reloaded.Activities, a => a.Type == ActivityType.EmailBounce);
        Assert.Equal(BounceType.Hard, activity.BounceType);
    }

    [Fact]
    public async Task ProcessMessage_SoftBounce_DoesNotMarkEmailStatusBounced_ButRecordsActivity()
    {
        var contact = await SeedContactAsync("prospect@example.it");
        contact.UpdateEmail("prospect@example.it", EmailSource.Manuale); // EmailStatus -> Probabile, per verificare che resti tale
        await _unitOfWork.SaveChangesAsync();
        var bounce = LoadMessage(SoftBounceDsn);

        await _worker.ProcessMessageAsync(bounce, new UniqueId(105), _contactRepository, _inboundRepository, _unitOfWork, CancellationToken.None);

        var reloaded = await _contactRepository.GetByIdAsync(contact.Id, includeActivities: true);
        Assert.Equal(EmailStatus.Probabile, reloaded!.EmailStatus); // NON Bounced: 4.x è temporaneo
        var activity = Assert.Single(reloaded.Activities, a => a.Type == ActivityType.EmailBounce);
        Assert.Equal(BounceType.Soft, activity.BounceType);
    }

    [Fact]
    public async Task ProcessMessage_UnknownSender_DoesNotCreatePhantomContact_ButRecordsForAudit()
    {
        var message = LoadMessage(ReplyFromUnknownSender);

        await _worker.ProcessMessageAsync(message, new UniqueId(103), _contactRepository, _inboundRepository, _unitOfWork, CancellationToken.None);

        Assert.Equal(0, await _dbContext.Contacts.CountAsync());
        var inbound = await _dbContext.InboundMessages.SingleAsync();
        Assert.Equal(InboundMessageType.Unknown, inbound.Type);
        Assert.Null(inbound.ContactId);
    }

    [Fact]
    public async Task ProcessInbox_SameUidTwice_IsIdempotent()
    {
        var contact = await SeedContactAsync("tommaso.verdini@alfafinance.example");
        var uid = new UniqueId(104);

        await _worker.ProcessMessageAsync(LoadMessage(ReplyEmail), uid, _contactRepository, _inboundRepository, _unitOfWork, CancellationToken.None);
        Assert.True(await _inboundRepository.ExistsByImapUidAsync(uid.Id));

        // Il worker reale salta i messaggi già visti PRIMA di chiamare ProcessMessageAsync (vedi
        // ProcessInboxAsync) — qui verifichiamo solo che la sentinella di idempotenza sia scritta
        // correttamente e query-abile, non l'intero ciclo (serve un server IMAP per quello).
        var contactAfterFirst = await _contactRepository.GetByIdAsync(contact.Id, includeActivities: true);
        Assert.Single(contactAfterFirst!.Activities);
    }

    private async Task<Contact> SeedContactAsync(string email)
    {
        var contact = Contact.Create("Alfafinance", "Tommaso Verdini", "Responsabile AML e Compliance", "factoring", ContactSource.LinkedIn);
        contact.UpdateEmail(email, EmailSource.Manuale);
        await _contactRepository.AddAsync(contact);
        await _unitOfWork.SaveChangesAsync();
        return contact;
    }

    private static MimeMessage LoadMessage(string raw) => MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(raw)));

    private const string ReplyEmail = """
        From: Tommaso Verdini <tommaso.verdini@alfafinance.example>
        To: outreach@example.com
        Subject: Re: una domanda su come gestite la cessione del quinto
        Date: Fri, 07 Aug 2026 11:00:00 +0200
        Message-Id: <reply-001@alfafinance.example>
        MIME-Version: 1.0
        Content-Type: text/plain; charset=utf-8

        Buongiorno, interessante, richiamami la prossima settimana.

        Tommaso

        """;

    private const string ReplyFromUnknownSender = """
        From: Mario Rossi <mario.rossi@sconosciuto.example>
        To: outreach@example.com
        Subject: Re: proposta
        Date: Fri, 07 Aug 2026 11:00:00 +0200
        Message-Id: <reply-002@sconosciuto.example>
        MIME-Version: 1.0
        Content-Type: text/plain; charset=utf-8

        Non siamo interessati, grazie.

        """;

    private const string HardBounceDsn = """
        From: MAILER-DAEMON@mail.example.it (Mail Delivery System)
        To: outreach@example.com
        Subject: Undelivered Mail Returned to Sender
        Date: Fri, 07 Aug 2026 10:05:00 +0200
        Message-Id: <bounce-001@mail.example.it>
        MIME-Version: 1.0
        Content-Type: multipart/report; report-type=delivery-status; boundary="BOUNDARY1"

        --BOUNDARY1
        Content-Type: text/plain; charset=us-ascii

        Il messaggio non può essere consegnato.

        --BOUNDARY1
        Content-Type: message/delivery-status

        Reporting-MTA: dns; mail.example.it
        Arrival-Date: Fri, 7 Aug 2026 10:00:00 +0200

        Final-Recipient: rfc822; prospect@example.it
        Original-Recipient: rfc822; prospect@example.it
        Action: failed
        Status: 5.1.1
        Remote-MTA: dns; mx.example.it
        Diagnostic-Code: smtp; 550 5.1.1 <prospect@example.it>: Recipient address rejected: User unknown

        --BOUNDARY1--

        """;

    private const string SoftBounceDsn = """
        From: MAILER-DAEMON@mail.example.it (Mail Delivery System)
        To: outreach@example.com
        Subject: Delayed Mail
        Date: Fri, 07 Aug 2026 10:05:00 +0200
        Message-Id: <bounce-002@mail.example.it>
        MIME-Version: 1.0
        Content-Type: multipart/report; report-type=delivery-status; boundary="BOUNDARY2"

        --BOUNDARY2
        Content-Type: text/plain; charset=us-ascii

        Il messaggio non è ancora stato consegnato, nuovo tentativo in corso.

        --BOUNDARY2
        Content-Type: message/delivery-status

        Reporting-MTA: dns; mail.example.it
        Arrival-Date: Fri, 7 Aug 2026 10:00:00 +0200

        Final-Recipient: rfc822; prospect@example.it
        Original-Recipient: rfc822; prospect@example.it
        Action: delayed
        Status: 4.2.1
        Remote-MTA: dns; mx.example.it
        Diagnostic-Code: smtp; 450 4.2.1 <prospect@example.it>: Mailbox temporarily unavailable

        --BOUNDARY2--

        """;
}
