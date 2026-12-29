using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>Un passo di una <see cref="Sequence"/> — creato solo tramite <see cref="Sequence.AddStep"/>, mai autonomamente (appartiene interamente al suo aggregato).</summary>
public class SequenceStep
{
    public Guid Id { get; private set; }
    public Guid SequenceId { get; private set; }
    public int Order { get; private set; }
    public int DelayDays { get; private set; }
    public string TemplateKey { get; private set; } = string.Empty;
    public SequenceChannel Channel { get; private set; }
    public StepCondition Condition { get; private set; }

    private SequenceStep()
    {
    }

    internal static SequenceStep Create(Guid sequenceId, int order, int delayDays, string templateKey, SequenceChannel channel, StepCondition condition) =>
        new()
        {
            Id = Guid.NewGuid(),
            SequenceId = sequenceId,
            Order = order,
            DelayDays = delayDays,
            TemplateKey = templateKey,
            Channel = channel,
            Condition = condition
        };
}
