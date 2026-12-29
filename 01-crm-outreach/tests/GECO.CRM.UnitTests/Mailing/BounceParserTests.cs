using System.Text;
using GECO.CRM.Worker.Mailing;
using MimeKit;

namespace GECO.CRM.UnitTests.Mailing;

public class BounceParserTests
{
    [Fact]
    public void Parse_PostfixHardBounce_ReturnsRecipientAndStatus()
    {
        var message = Load(PostfixHardBounceDsn);

        var result = BounceParser.Parse(message);

        Assert.True(result.IsHardBounce);
        Assert.Equal("prospect@example.it", result.RecipientEmail);
        Assert.Equal("5.1.1", result.StatusCode);
        Assert.Contains("550 5.1.1", result.DiagnosticCode);
    }

    [Fact]
    public void Parse_TemporaryFailureDsn_IsNotHardBounce_ButStillExtractsRecipient()
    {
        var message = Load(TemporaryFailureDsn);

        var result = BounceParser.Parse(message);

        Assert.False(result.IsHardBounce); // 4.x = temporaneo (mailbox piena), non un indirizzo invalido
        Assert.Equal("prospect@example.it", result.RecipientEmail);
        Assert.Equal("4.2.2", result.StatusCode);
    }

    [Fact]
    public void Parse_RegularEmail_IsNotABounce()
    {
        var message = Load(RegularReplyEmail);

        var result = BounceParser.Parse(message);

        Assert.Equal(BounceParseResult.NotABounce, result);
    }

    private static MimeMessage Load(string raw) =>
        MimeMessage.Load(new MemoryStream(Encoding.UTF8.GetBytes(raw)));

    // Formato Postfix reale (RFC 3464) — "550 5.1.1 ... User unknown" è l'esempio citato nel design doc.
    private const string PostfixHardBounceDsn = """
        From: MAILER-DAEMON@mail.example.it (Mail Delivery System)
        To: outreach@example.com
        Subject: Undelivered Mail Returned to Sender
        Date: Fri, 07 Aug 2026 10:05:00 +0200
        Message-Id: <bounce-001@mail.example.it>
        MIME-Version: 1.0
        Content-Type: multipart/report; report-type=delivery-status; boundary="BOUNDARY1"

        --BOUNDARY1
        Content-Type: text/plain; charset=us-ascii

        This is the mail system at host mail.example.it.

        I'm sorry to have to inform you that your message could not
        be delivered to one or more recipients.

        <prospect@example.it>: host mx.example.it said: 550 5.1.1
            <prospect@example.it>: Recipient address rejected: User unknown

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

    private const string TemporaryFailureDsn = """
        From: MAILER-DAEMON@mail.example.it (Mail Delivery System)
        To: outreach@example.com
        Subject: Delivery Status Notification (Delay)
        Date: Fri, 07 Aug 2026 10:05:00 +0200
        Message-Id: <bounce-002@mail.example.it>
        MIME-Version: 1.0
        Content-Type: multipart/report; report-type=delivery-status; boundary="BOUNDARY2"

        --BOUNDARY2
        Content-Type: text/plain; charset=us-ascii

        Il messaggio è in coda: la mailbox del destinatario è piena.

        --BOUNDARY2
        Content-Type: message/delivery-status

        Reporting-MTA: dns; mail.example.it
        Arrival-Date: Fri, 7 Aug 2026 10:00:00 +0200

        Final-Recipient: rfc822; prospect@example.it
        Action: delayed
        Status: 4.2.2
        Remote-MTA: dns; mx.example.it
        Diagnostic-Code: smtp; 452 4.2.2 Mailbox full

        --BOUNDARY2--

        """;

    private const string RegularReplyEmail = """
        From: Tommaso Verdini <tommaso.verdini@alfafinance.example>
        To: outreach@example.com
        Subject: Re: una domanda su come gestite la cessione del quinto
        Date: Fri, 07 Aug 2026 11:00:00 +0200
        Message-Id: <reply-001@alfafinance.example>
        MIME-Version: 1.0
        Content-Type: text/plain; charset=utf-8

        Buongiorno, interessante, possiamo sentirci la prossima settimana?

        Tommaso

        """;
}
