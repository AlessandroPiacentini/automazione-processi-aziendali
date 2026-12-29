using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class SequenceTests
{
    [Fact]
    public void Create_StartsInactive_VersionOne()
    {
        var sequence = Sequence.Create(Guid.NewGuid(), "dogane-3-tocchi", "Dogane — 3 tocchi");

        Assert.False(sequence.IsActive);
        Assert.Equal(1, sequence.Version);
        Assert.Empty(sequence.Steps);
    }

    [Fact]
    public void Create_LowercasesKey()
    {
        var sequence = Sequence.Create(Guid.NewGuid(), "Dogane-Standard", "Dogane");

        Assert.Equal("dogane-standard", sequence.Key);
    }

    [Fact]
    public void AddStep_AppendsInOrder()
    {
        var sequence = Sequence.Create(Guid.NewGuid(), "cqs-standard", "CQS");

        sequence.AddStep(1, 0, "cqs-vertici", SequenceChannel.Email, StepCondition.Sempre);
        sequence.AddStep(2, 4, "cqs-follow-up-4gg", SequenceChannel.Email, StepCondition.NoReply);

        Assert.Equal(2, sequence.Steps.Count);
        Assert.Contains(sequence.Steps, s => s.Order == 1 && s.DelayDays == 0);
        Assert.Contains(sequence.Steps, s => s.Order == 2 && s.DelayDays == 4 && s.Condition == StepCondition.NoReply);
    }

    [Fact]
    public void AddStep_DuplicateOrder_Throws()
    {
        var sequence = Sequence.Create(Guid.NewGuid(), "cqs-standard", "CQS");
        sequence.AddStep(1, 0, "cqs-vertici", SequenceChannel.Email, StepCondition.Sempre);

        Assert.Throws<InvalidOperationException>(() => sequence.AddStep(1, 4, "altro", SequenceChannel.Email, StepCondition.NoReply));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void AddStep_NonPositiveOrder_Throws(int order)
    {
        var sequence = Sequence.Create(Guid.NewGuid(), "cqs-standard", "CQS");

        Assert.Throws<ArgumentOutOfRangeException>(() => sequence.AddStep(order, 0, "cqs-vertici", SequenceChannel.Email, StepCondition.Sempre));
    }

    [Fact]
    public void AddStep_NegativeDelay_Throws()
    {
        var sequence = Sequence.Create(Guid.NewGuid(), "cqs-standard", "CQS");

        Assert.Throws<ArgumentOutOfRangeException>(() => sequence.AddStep(1, -1, "cqs-vertici", SequenceChannel.Email, StepCondition.Sempre));
    }

    [Fact]
    public void Activate_Deactivate_ToggleIsActive()
    {
        var sequence = Sequence.Create(Guid.NewGuid(), "cqs-standard", "CQS");

        sequence.Activate();
        Assert.True(sequence.IsActive);

        sequence.Deactivate();
        Assert.False(sequence.IsActive);
    }
}
