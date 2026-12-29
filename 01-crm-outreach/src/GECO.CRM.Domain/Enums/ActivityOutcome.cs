namespace GECO.CRM.Domain.Enums;

/// <summary>Sentiment strutturato su una risposta (DmRisposta/EmailRisposta) — sostituisce il testo libero per l'analytics.</summary>
public enum ActivityOutcome
{
    Positiva,
    Negativa,
    Neutra,
    Referral,
    NonRecapitabile
}
