namespace GECO.CRM.Domain.Enums;

/// <summary>
/// Le sei categorie decisionali chiuse, più
/// <see cref="Tracciamento"/>, che non è una settima categoria decisionale: è l'etichetta per eventi
/// registrati per memoria che non richiedono nessuna decisione (es. un override di regola morbida).
/// </summary>
public enum EscalationType
{
    ClaimNonVerificabile,
    RispostaAmbigua,
    ConflittoContatto,
    DeviazionePerimetro,
    SogliaMetrica,
    TesiInvalidata,
    Tracciamento
}
