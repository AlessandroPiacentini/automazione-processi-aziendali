using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Web.Components.Ui;

/// <summary>Etichetta + variante colore per una chip di stato.</summary>
public readonly record struct ChipSpec(string Label, string Variant, bool Strike = false);

/// <summary>
/// Mappa UNICA enum→colore→etichetta. Usata da <see cref="StatusChip"/> ovunque
/// (tabella, kanban, dettaglio, grafici) — non duplicare questa logica altrove.
/// </summary>
public static class StatusMaps
{
    public static ChipSpec ForStage(Stage stage) => stage switch
    {
        Stage.Nuovo => new("Nuovo", "neutral"),
        Stage.Contattato => new("Contattato", "info"),
        Stage.Accettato => new("Accettato", "accent"),
        Stage.Risposto => new("Risposto", "success"),
        Stage.CallFissata => new("Call fissata", "brand-solid"),
        Stage.NonInTarget => new("Non in target", "neutral", Strike: true),
        Stage.Vinto => new("Vinto", "success-solid"),
        Stage.Perso => new("Perso", "danger"),
        _ => new(stage.ToString(), "neutral")
    };

    public static ChipSpec ForEmailStatus(EmailStatus status) => status switch
    {
        EmailStatus.DaReperire => new("Da reperire", "neutral"),
        EmailStatus.Probabile => new("Probabile", "warning"),
        EmailStatus.Consegnata => new("Consegnata", "info"),
        EmailStatus.Verificata => new("Verificata", "success"),
        EmailStatus.Bounced => new("Bounce", "danger"),
        EmailStatus.NonValida => new("Non valida", "danger-tenue"),
        _ => new(status.ToString(), "neutral")
    };

    public static ChipSpec ForLinkedInStatus(LinkedInStatus status) => status switch
    {
        LinkedInStatus.NonInviato => new("Non inviato", "neutral"),
        LinkedInStatus.InSospeso => new("In sospeso", "warning"),
        LinkedInStatus.Accettato => new("Accettato", "success"),
        LinkedInStatus.Bloccato => new("Bloccato", "danger"),
        LinkedInStatus.NonCollegabile => new("Non collegabile", "neutral-tenue"),
        _ => new(status.ToString(), "neutral")
    };

    /// <summary>Sentiment risposta = <see cref="ActivityOutcome"/> nel dominio.</summary>
    public static ChipSpec ForSentiment(ActivityOutcome outcome) => outcome switch
    {
        ActivityOutcome.Positiva => new("Positiva", "success"),
        ActivityOutcome.Negativa => new("Negativa", "danger"),
        ActivityOutcome.Neutra => new("Neutra", "neutral"),
        ActivityOutcome.Referral => new("Referral", "accent"),
        ActivityOutcome.NonRecapitabile => new("Non recapitabile", "warning"),
        _ => new(outcome.ToString(), "neutral")
    };

    public static ChipSpec ForSegmento(string? segment) => segment?.Trim().ToLowerInvariant() switch
    {
        "vertici" => new("Vertici", "brand-solid"),
        "operations" => new("Operations", "accent"),
        _ => new("—", "neutral")
    };

    public static ChipSpec ForSendStatus(SendStatus status) => status switch
    {
        SendStatus.InCoda => new("In coda", "warning"),
        SendStatus.Inviata => new("Inviata", "success"),
        SendStatus.Fallita => new("Fallita", "danger"),
        SendStatus.Annullata => new("Annullata", "neutral-tenue"),
        _ => new(status.ToString(), "neutral")
    };

    public static ChipSpec ForVerticalStatus(VerticalStatus status) => status switch
    {
        VerticalStatus.Bozza => new("Bozza", "neutral"),
        VerticalStatus.Attivo => new("Attivo", "success"),
        VerticalStatus.InPausa => new("In pausa", "warning"),
        VerticalStatus.Archiviato => new("Archiviato", "neutral-tenue", Strike: true),
        _ => new(status.ToString(), "neutral")
    };

    public static ChipSpec ForAziendaStatus(AziendaStatus status) => status switch
    {
        AziendaStatus.Candidata => new("Candidata", "neutral"),
        AziendaStatus.Qualificata => new("Qualificata", "info"),
        AziendaStatus.InLavorazione => new("In lavorazione", "warning"),
        AziendaStatus.Scartata => new("Scartata", "danger-tenue", Strike: true),
        AziendaStatus.Cliente => new("Cliente", "success-solid"),
        _ => new(status.ToString(), "neutral")
    };

    public static ChipSpec ForCallEsito(CallEsito esito) => esito switch
    {
        CallEsito.Vinta => new("Vinta", "success-solid"),
        CallEsito.Persa => new("Persa", "danger"),
        CallEsito.NoShow => new("No show", "neutral-tenue"),
        CallEsito.InCorso => new("In corso", "info"),
        CallEsito.Rimandata => new("Rimandata", "warning"),
        _ => new(esito.ToString(), "neutral")
    };

    public static ChipSpec ForRunStatus(RunStatus status) => status switch
    {
        RunStatus.InCorso => new("In corso", "info"),
        RunStatus.Completato => new("Completato", "success"),
        RunStatus.Fallito => new("Fallito", "danger"),
        RunStatus.Interrotto => new("Interrotto", "warning"),
        _ => new(status.ToString(), "neutral")
    };

    /// <summary>Outcome di una AgentDecision — stringa libera (AgentDecision.ValidOutcomes), non un enum.</summary>
    public static ChipSpec ForDecisionOutcome(string outcome) => outcome switch
    {
        "Applied" => new("Applicata", "success"),
        "Rejected" => new("Rifiutata", "danger"),
        "Deferred" => new("Rimandata", "warning"),
        _ => new(outcome, "neutral")
    };
}
