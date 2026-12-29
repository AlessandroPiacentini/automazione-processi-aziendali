using GECO.CRM.Domain.Enums;

namespace GECO.CRM.Domain.Entities;

/// <summary>Una sequenza di follow-up per verticale. I passi (<see cref="SequenceStep"/>) sono parte dell'aggregato, mai modificati indipendentemente.</summary>
public class Sequence
{
    public Guid Id { get; private set; }
    public Guid VerticalId { get; private set; }
    public string Key { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public bool IsActive { get; private set; }
    public int Version { get; private set; }

    private readonly List<SequenceStep> _steps = [];
    public IReadOnlyCollection<SequenceStep> Steps => _steps.AsReadOnly();

    private Sequence()
    {
    }

    public static Sequence Create(Guid verticalId, string key, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return new Sequence
        {
            Id = Guid.NewGuid(),
            VerticalId = verticalId,
            Key = key.Trim().ToLowerInvariant(),
            Name = name,
            IsActive = false,
            Version = 1
        };
    }

    public SequenceStep AddStep(int order, int delayDays, string templateKey, SequenceChannel channel, StepCondition condition)
    {
        if (order <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(order), "L'ordine di un passo deve essere positivo.");
        }
        if (delayDays < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(delayDays), "Il delay non può essere negativo.");
        }
        if (_steps.Any(s => s.Order == order))
        {
            throw new InvalidOperationException($"Esiste già un passo con Order={order} in questa sequenza.");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(templateKey);

        var step = SequenceStep.Create(Id, order, delayDays, templateKey, channel, condition);
        _steps.Add(step);
        return step;
    }

    public void Activate() => IsActive = true;

    public void Deactivate() => IsActive = false;

    /// <summary>Necessario perché outreach_upsert_sequence deve poter rinominare, non solo creare (stesso pattern di Vertical.Rename/Azienda.Rename).</summary>
    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }
}
