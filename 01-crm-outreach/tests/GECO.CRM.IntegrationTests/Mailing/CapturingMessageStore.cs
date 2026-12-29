using System.Buffers;
using System.Collections.Concurrent;
using MimeKit;
using SmtpServer;
using SmtpServer.Protocol;
using SmtpServer.Storage;

namespace GECO.CRM.IntegrationTests.Mailing;

/// <summary>Server SMTP fittizio in-process: cattura i messaggi invece di spedirli davvero.</summary>
public class CapturingMessageStore : MessageStore
{
    public ConcurrentBag<MimeMessage> Messages { get; } = [];

    public override Task<SmtpResponse> SaveAsync(ISessionContext context, IMessageTransaction transaction, ReadOnlySequence<byte> buffer, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream(buffer.ToArray());
        Messages.Add(MimeMessage.Load(stream));
        return Task.FromResult(SmtpResponse.Ok);
    }
}
