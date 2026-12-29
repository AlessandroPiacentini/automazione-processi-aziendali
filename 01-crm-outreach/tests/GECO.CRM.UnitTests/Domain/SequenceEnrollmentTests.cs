using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class SequenceEnrollmentTests
{
    [Fact]
    public void Create_StartsActive()
    {
        var enrollment = SequenceEnrollment.Create(Guid.NewGuid(), Guid.NewGuid(), currentStep: 0, nextStepDueAt: DateTime.UtcNow);

        Assert.Equal(EnrollmentStatus.Attiva, enrollment.Status);
        Assert.Null(enrollment.StopReason);
    }

    [Fact]
    public void Create_NegativeCurrentStep_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => SequenceEnrollment.Create(Guid.NewGuid(), Guid.NewGuid(), currentStep: -1, nextStepDueAt: null));
    }

    [Fact]
    public void AdvanceToNextStep_IncrementsAndReschedules()
    {
        var enrollment = SequenceEnrollment.Create(Guid.NewGuid(), Guid.NewGuid(), currentStep: 1, nextStepDueAt: null);
        var before = DateTime.UtcNow;

        enrollment.AdvanceToNextStep(4);

        Assert.Equal(2, enrollment.CurrentStep);
        Assert.NotNull(enrollment.NextStepDueAt);
        Assert.InRange(enrollment.NextStepDueAt!.Value, before.AddDays(4), DateTime.UtcNow.AddDays(4).AddSeconds(1));
    }

    [Fact]
    public void AdvanceToNextStep_AlreadyStopped_Throws()
    {
        var enrollment = SequenceEnrollment.Create(Guid.NewGuid(), Guid.NewGuid(), currentStep: 1, nextStepDueAt: null);
        enrollment.Stop("Risposto");

        Assert.Throws<InvalidOperationException>(() => enrollment.AdvanceToNextStep(4));
    }

    [Fact]
    public void Stop_CalledTwice_DoesNotThrow_KeepsFirstReason()
    {
        var enrollment = SequenceEnrollment.Create(Guid.NewGuid(), Guid.NewGuid(), currentStep: 1, nextStepDueAt: DateTime.UtcNow);

        enrollment.Stop("Risposto");
        enrollment.Stop("Unsubscribed"); // seconda chiamata: non deve sollevare né sovrascrivere il motivo

        Assert.Equal(EnrollmentStatus.Interrotta, enrollment.Status);
        Assert.Equal("Risposto", enrollment.StopReason);
    }

    [Fact]
    public void Stop_ClearsNextStepDueAt()
    {
        var enrollment = SequenceEnrollment.Create(Guid.NewGuid(), Guid.NewGuid(), currentStep: 1, nextStepDueAt: DateTime.UtcNow);

        enrollment.Stop("Bounced");

        Assert.Null(enrollment.NextStepDueAt);
    }

    [Fact]
    public void Complete_ActiveEnrollment_SetsCompletata()
    {
        var enrollment = SequenceEnrollment.Create(Guid.NewGuid(), Guid.NewGuid(), currentStep: 3, nextStepDueAt: DateTime.UtcNow);

        enrollment.Complete();

        Assert.Equal(EnrollmentStatus.Completata, enrollment.Status);
        Assert.Null(enrollment.NextStepDueAt);
    }

    [Fact]
    public void Complete_AlreadyStopped_Throws()
    {
        var enrollment = SequenceEnrollment.Create(Guid.NewGuid(), Guid.NewGuid(), currentStep: 1, nextStepDueAt: null);
        enrollment.Stop("Risposto");

        Assert.Throws<InvalidOperationException>(() => enrollment.Complete());
    }
}
