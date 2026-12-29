using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Verification;

/// <summary>Mappatura pura e condivisa da ogni punto che applica un esito di verifica a un Contact.</summary>
public static class EmailVerificationStatusMapper
{
    public static EmailStatus ToEmailStatus(EmailVerificationStatus verificationStatus, EmailStatus currentStatus) => verificationStatus switch
    {
        EmailVerificationStatus.Valid => EmailStatus.Verificata,
        EmailVerificationStatus.Invalid => EmailStatus.NonValida,
        EmailVerificationStatus.CatchAll => EmailStatus.Probabile,
        EmailVerificationStatus.Unknown => EmailStatus.Probabile,
        EmailVerificationStatus.RateLimited => currentStatus, // nessun cambiamento, ritenta dopo
        _ => currentStatus
    };
}
