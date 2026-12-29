using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class ContactTests
{
    private static Contact CreateContact() =>
        Contact.Create("Alfafinance", "Tommaso Verdini", "Responsabile AML e Compliance", "factoring", ContactSource.LinkedIn);

    [Fact]
    public void Create_SetsDefaults()
    {
        var contact = CreateContact();

        Assert.Equal(EmailStatus.DaReperire, contact.EmailStatus);
        Assert.Equal(Stage.Nuovo, contact.Stage);
        Assert.Equal(LinkedInStatus.NonInviato, contact.LinkedInStatus);
        Assert.False(contact.Unsubscribed);
        Assert.Empty(contact.Activities);
    }

    [Fact]
    public void MarkBounced_SetsEmailStatusAndAddsActivity()
    {
        var contact = CreateContact();

        contact.MarkBounced("550 5.1.1 user unknown");

        Assert.Equal(EmailStatus.Bounced, contact.EmailStatus);
        var activity = Assert.Single(contact.Activities);
        Assert.Equal(ActivityType.EmailBounce, activity.Type);
        Assert.Equal(ActivityChannel.Email, activity.Channel);
        Assert.Equal("550 5.1.1 user unknown", activity.Text);
    }

    [Fact]
    public void RecordReply_SetsStageToRispostoAndAddsActivity()
    {
        var contact = CreateContact();

        contact.RecordReply("Interessante, sentiamoci la prossima settimana");

        Assert.Equal(Stage.Risposto, contact.Stage);
        var activity = Assert.Single(contact.Activities);
        Assert.Equal(ActivityType.EmailRisposta, activity.Type);
        Assert.Equal("Interessante, sentiamoci la prossima settimana", activity.Text);
    }

    [Fact]
    public void MarkEmailSent_MovesStageFromNuovoToContattato()
    {
        var contact = CreateContact();

        contact.MarkEmailSent("ricerca-01");

        Assert.Equal(Stage.Contattato, contact.Stage);
        Assert.Equal("ricerca-01", contact.TemplateKey);
        Assert.Contains(contact.Activities, a => a.Type == ActivityType.EmailInviata);
    }

    [Fact]
    public void MarkEmailSent_DoesNotRegressStageWhenAlreadyPastNuovo()
    {
        var contact = CreateContact();
        contact.RecordReply("ok");

        contact.MarkEmailSent("follow-up");

        Assert.Equal(Stage.Risposto, contact.Stage);
    }

    [Fact]
    public void UpdateEmail_PromotesStatusFromDaReperireToProbabile()
    {
        var contact = CreateContact();

        contact.UpdateEmail("tommaso@alfafinance.example", EmailSource.PatternDedotto);

        Assert.Equal("tommaso@alfafinance.example", contact.Email);
        Assert.Equal(EmailStatus.Probabile, contact.EmailStatus);
    }

    [Fact]
    public void RegisterDmSent_SetsDmFieldsAndAddsActivity()
    {
        var contact = CreateContact();

        contact.RegisterDmSent("Ciao Tommaso, ...");

        Assert.True(contact.DmSent);
        Assert.NotNull(contact.DmSentAt);
        Assert.Equal("Ciao Tommaso, ...", contact.DmText);
        Assert.Contains(contact.Activities, a => a.Type == ActivityType.DmInviato);
    }

    [Fact]
    public void Unsubscribe_SetsFlag()
    {
        var contact = CreateContact();

        contact.Unsubscribe();

        Assert.True(contact.Unsubscribed);
    }

    [Fact]
    public void RecordCallOutcome_Vinto_SetsStageAndAddsActivityWithNote()
    {
        var contact = CreateContact();
        contact.ScheduleCall();

        contact.RecordCallOutcome(Stage.Vinto, "Confermato interesse, si procede con preventivo");

        Assert.Equal(Stage.Vinto, contact.Stage);
        var activity = Assert.Single(contact.Activities, a => a.Type == ActivityType.EsitoCall);
        Assert.Equal("Confermato interesse, si procede con preventivo", activity.Text);
    }

    [Fact]
    public void RecordCallOutcome_Perso_SetsStage()
    {
        var contact = CreateContact();

        contact.RecordCallOutcome(Stage.Perso, "Preferisce restare con il fornitore attuale");

        Assert.Equal(Stage.Perso, contact.Stage);
    }

    [Theory]
    [InlineData(Stage.Nuovo)]
    [InlineData(Stage.CallFissata)]
    [InlineData(Stage.Risposto)]
    public void RecordCallOutcome_RejectsAnyStageOtherThanVintoOrPerso(Stage invalidOutcome)
    {
        var contact = CreateContact();

        Assert.Throws<ArgumentOutOfRangeException>(() => contact.RecordCallOutcome(invalidOutcome, "nota"));
    }

    [Fact]
    public void RecordCallOutcome_RequiresNonEmptyNote()
    {
        var contact = CreateContact();

        Assert.Throws<ArgumentException>(() => contact.RecordCallOutcome(Stage.Vinto, ""));
    }

    [Fact]
    public void MarkBounced_Soft_DoesNotChangeEmailStatus()
    {
        var contact = CreateContact();
        contact.UpdateEmail("tommaso@alfafinance.example", EmailSource.PatternDedotto);

        contact.MarkBounced("450 4.2.1 mailbox temporarily unavailable", BounceType.Soft);

        Assert.Equal(EmailStatus.Probabile, contact.EmailStatus);
        var activity = Assert.Single(contact.Activities);
        Assert.Equal(BounceType.Soft, activity.BounceType);
    }

    [Fact]
    public void MarkBounced_Hard_SetsEmailStatusBounced()
    {
        var contact = CreateContact();

        contact.MarkBounced("550 5.1.1 user unknown", BounceType.Hard);

        Assert.Equal(EmailStatus.Bounced, contact.EmailStatus);
        Assert.Equal(BounceType.Hard, Assert.Single(contact.Activities).BounceType);
    }

    [Fact]
    public void RecordReply_WithOutcome_StoresStructuredSentiment()
    {
        var contact = CreateContact();

        contact.RecordReply("Interessati, fissiamo una demo", ActivityOutcome.Positiva);

        Assert.Equal(ActivityOutcome.Positiva, Assert.Single(contact.Activities).Outcome);
    }

    [Fact]
    public void ScheduleCall_StoresScheduledAt()
    {
        var contact = CreateContact();
        var when = new DateTime(2026, 9, 1, 10, 0, 0, DateTimeKind.Utc);

        contact.ScheduleCall(when, "conferma su LinkedIn");

        Assert.Equal(Stage.CallFissata, contact.Stage);
        var activity = Assert.Single(contact.Activities);
        Assert.Equal(when, activity.ScheduledAt);
        Assert.Equal("conferma su LinkedIn", activity.Text);
    }

    [Theory]
    [InlineData(CallEsito.Vinta, Stage.Vinto)]
    [InlineData(CallEsito.Persa, Stage.Perso)]
    [InlineData(CallEsito.InCorso, Stage.CallFissata)]
    [InlineData(CallEsito.Rimandata, Stage.CallFissata)]
    [InlineData(CallEsito.NoShow, Stage.CallFissata)]
    public void RecordCallEsito_MapsEsitoToStage(CallEsito esito, Stage expectedStage)
    {
        var contact = CreateContact();
        contact.ScheduleCall();

        contact.RecordCallEsito(esito, "nota libera");

        Assert.Equal(expectedStage, contact.Stage);
        var activity = Assert.Single(contact.Activities, a => a.Type == ActivityType.EsitoCall);
        Assert.Equal(esito, activity.CallEsito);
    }

    [Fact]
    public void RecordCallOutcome_StillPopulatesCallEsito_ForBackwardCompatibility()
    {
        var contact = CreateContact();

        contact.RecordCallOutcome(Stage.Vinto, "nota");

        Assert.Equal(CallEsito.Vinta, Assert.Single(contact.Activities).CallEsito);
    }

    [Fact]
    public void SetEmailStatus_OverridesStatusAsManualCorrection_WithoutAddingActivity()
    {
        var contact = CreateContact();
        contact.UpdateEmail("tommaso@alfafinance.example", EmailSource.PatternDedotto);
        Assert.Equal(EmailStatus.Probabile, contact.EmailStatus);

        contact.SetEmailStatus(EmailStatus.Verificata);

        Assert.Equal(EmailStatus.Verificata, contact.EmailStatus);
        Assert.Empty(contact.Activities);
    }

    [Fact]
    public void AssignToAzienda_SetsAziendaIdAndAlignsCompany()
    {
        var contact = CreateContact();
        var aziendaId = Guid.NewGuid();

        contact.AssignToAzienda(aziendaId, "Alfafinance S.p.A.");

        Assert.Equal(aziendaId, contact.AziendaId);
        Assert.Equal("Alfafinance S.p.A.", contact.Company);
    }

    [Fact]
    public void AssignToAzienda_EmptyName_Throws()
    {
        var contact = CreateContact();

        Assert.Throws<ArgumentException>(() => contact.AssignToAzienda(Guid.NewGuid(), ""));
    }

    [Fact]
    public void AssignToVertical_SetsVerticalId()
    {
        var contact = CreateContact();
        var verticalId = Guid.NewGuid();

        contact.AssignToVertical(verticalId);

        Assert.Equal(verticalId, contact.VerticalId);
    }

    [Fact]
    public void SetPriorityScore_SetsField()
    {
        var contact = CreateContact();

        contact.SetPriorityScore(42);

        Assert.Equal(42, contact.PriorityScore);
    }

    [Fact]
    public void TouchNow_SetsLastTouchedAt()
    {
        var contact = CreateContact();
        Assert.Null(contact.LastTouchedAt);

        contact.TouchNow();

        Assert.NotNull(contact.LastTouchedAt);
    }

    [Fact]
    public void MarkEmailSent_WithDecisionId_PropagatesToActivity()
    {
        var contact = CreateContact();
        var decisionId = Guid.NewGuid();

        contact.MarkEmailSent("ricerca-01", decisionId: decisionId);

        var activity = Assert.Single(contact.Activities);
        Assert.Equal(decisionId, activity.DecisionId);
    }

    [Fact]
    public void RecordReply_WithoutDecisionId_LeavesActivityUnlinked()
    {
        var contact = CreateContact();

        contact.RecordReply("interessati");

        var activity = Assert.Single(contact.Activities);
        Assert.Null(activity.DecisionId);
    }
}
