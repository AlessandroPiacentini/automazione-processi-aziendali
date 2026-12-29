using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Verification;

namespace GECO.CRM.UnitTests.Domain;

public class EmailVerificationCacheTests
{
    [Fact]
    public void Create_LowercasesAndTrimsEmail()
    {
        var entry = EmailVerificationCache.Create("  Mario.Rossi@Example.COM  ", EmailVerificationStatus.Valid, null, "syntax-mx", DateTime.UtcNow);

        Assert.Equal("mario.rossi@example.com", entry.Email);
    }

    [Fact]
    public void Update_OverwritesInPlace_KeepsSameId()
    {
        var entry = EmailVerificationCache.Create("mario.rossi@example.com", EmailVerificationStatus.Unknown, null, "syntax-mx", DateTime.UtcNow);
        var originalId = entry.Id;

        var checkedAt = DateTime.UtcNow;
        entry.Update(EmailVerificationStatus.Valid, "confermato", "external-api", checkedAt);

        Assert.Equal(originalId, entry.Id);
        Assert.Equal(EmailVerificationStatus.Valid, entry.Status);
        Assert.Equal("confermato", entry.Detail);
        Assert.Equal("external-api", entry.Provider);
        Assert.Equal(checkedAt, entry.CheckedAt);
    }
}
