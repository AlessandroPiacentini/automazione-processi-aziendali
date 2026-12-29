using GECO.CRM.Domain.Enums;
using GECO.CRM.Domain.Verification;

namespace GECO.CRM.UnitTests.Domain;

public class EmailVerificationStatusMapperTests
{
    [Theory]
    [InlineData(EmailVerificationStatus.Valid, EmailStatus.Verificata)]
    [InlineData(EmailVerificationStatus.Invalid, EmailStatus.NonValida)]
    [InlineData(EmailVerificationStatus.CatchAll, EmailStatus.Probabile)]
    [InlineData(EmailVerificationStatus.Unknown, EmailStatus.Probabile)]
    public void ToEmailStatus_MapsAccordingToSpec(EmailVerificationStatus verificationStatus, EmailStatus expected)
    {
        var result = EmailVerificationStatusMapper.ToEmailStatus(verificationStatus, EmailStatus.DaReperire);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void ToEmailStatus_RateLimited_LeavesCurrentStatusUnchanged()
    {
        var result = EmailVerificationStatusMapper.ToEmailStatus(EmailVerificationStatus.RateLimited, EmailStatus.Probabile);

        Assert.Equal(EmailStatus.Probabile, result);
    }
}
