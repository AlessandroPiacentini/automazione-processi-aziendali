namespace GECO.CRM.Infrastructure.Verification;

/// <summary>Un solo valore configurabile: <c>Outreach:EmailVerification:MaxVerificationsPerDay</c>.</summary>
public sealed class EmailVerificationOptions
{
    public int MaxVerificationsPerDay { get; set; } = 100;
}
