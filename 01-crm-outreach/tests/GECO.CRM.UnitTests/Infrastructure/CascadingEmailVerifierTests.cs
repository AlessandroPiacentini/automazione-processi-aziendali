using GECO.CRM.Domain.Verification;
using GECO.CRM.Infrastructure.Verification;

namespace GECO.CRM.UnitTests.Infrastructure;

public class CascadingEmailVerifierTests
{
    private sealed class FakeVerifier(EmailVerificationStatus status) : IEmailVerifier
    {
        public int CallCount { get; private set; }

        public Task<EmailVerificationResult> VerifyAsync(string email, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(new EmailVerificationResult(status, null, "fake", DateTime.UtcNow));
        }
    }

    [Fact]
    public async Task FirstUnknown_SecondValid_StopsAtSecond()
    {
        var first = new FakeVerifier(EmailVerificationStatus.Unknown);
        var second = new FakeVerifier(EmailVerificationStatus.Valid);
        var cascade = new CascadingEmailVerifier([first, second]);

        var result = await cascade.VerifyAsync("mario.rossi@example.com");

        Assert.Equal(EmailVerificationStatus.Valid, result.Status);
        Assert.Equal(1, first.CallCount);
        Assert.Equal(1, second.CallCount);
    }

    [Fact]
    public async Task FirstDecisive_SecondNeverCalled()
    {
        var first = new FakeVerifier(EmailVerificationStatus.Invalid);
        var second = new FakeVerifier(EmailVerificationStatus.Valid);
        var cascade = new CascadingEmailVerifier([first, second]);

        var result = await cascade.VerifyAsync("mario.rossi@example.com");

        Assert.Equal(EmailVerificationStatus.Invalid, result.Status);
        Assert.Equal(1, first.CallCount);
        Assert.Equal(0, second.CallCount);
    }

    [Fact]
    public async Task AllUnknown_ReturnsLastUnknown()
    {
        var first = new FakeVerifier(EmailVerificationStatus.Unknown);
        var second = new FakeVerifier(EmailVerificationStatus.Unknown);
        var cascade = new CascadingEmailVerifier([first, second]);

        var result = await cascade.VerifyAsync("mario.rossi@example.com");

        Assert.Equal(EmailVerificationStatus.Unknown, result.Status);
        Assert.Equal("fake", result.Provider);
    }

    [Fact]
    public async Task EmptyCascade_Throws()
    {
        var cascade = new CascadingEmailVerifier([]);

        await Assert.ThrowsAsync<InvalidOperationException>(() => cascade.VerifyAsync("mario.rossi@example.com"));
    }

    [Fact]
    public async Task SingleVerifier_OnlyOneInChain_ReturnsItsResultRegardlessOfStatus()
    {
        var only = new FakeVerifier(EmailVerificationStatus.Unknown);
        var cascade = new CascadingEmailVerifier([only]);

        var result = await cascade.VerifyAsync("mario.rossi@example.com");

        Assert.Equal(EmailVerificationStatus.Unknown, result.Status);
        Assert.Equal(1, only.CallCount);
    }
}
