using GECO.CRM.Domain.Experiments;

namespace GECO.CRM.UnitTests.Domain;

public class ArmAssignerTests
{
    [Fact]
    public void Assign_SameContactAndTemplateKey_AlwaysReturnsSameArm()
    {
        var contactId = Guid.NewGuid();
        string[] arms = ["champion", "challenger-a"];

        var first = ArmAssigner.Assign(contactId, "ricerca-01", arms);
        var second = ArmAssigner.Assign(contactId, "ricerca-01", arms);
        var third = ArmAssigner.Assign(contactId, "ricerca-01", arms);

        Assert.Equal(first, second);
        Assert.Equal(first, third);
    }

    [Fact]
    public void Assign_SameContactDifferentTemplateKey_CanDiffer()
    {
        // Non un requisito ("può" differire, non "deve") — verifica solo che templateKey entri nell'hash,
        // non solo contactId (altrimenti un contatto avrebbe sempre lo stesso braccio su ogni esperimento).
        var contactId = Guid.NewGuid();
        string[] arms = ["champion", "challenger-a"];

        var assignments = Enumerable.Range(0, 50)
            .Select(i => ArmAssigner.Assign(contactId, $"template-{i}", arms))
            .Distinct()
            .ToList();

        Assert.True(assignments.Count > 1, "Con 50 templateKey diverse ci si aspetta almeno una variazione di braccio.");
    }

    [Fact]
    public void Assign_SingleArm_AlwaysReturnsIt()
    {
        var result = ArmAssigner.Assign(Guid.NewGuid(), "ricerca-01", ["champion"]);

        Assert.Equal("champion", result);
    }

    [Fact]
    public void Assign_NoArms_Throws()
    {
        Assert.Throws<ArgumentException>(() => ArmAssigner.Assign(Guid.NewGuid(), "ricerca-01", []));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Assign_DistributionOver1000Ids_IsCloseToEquipartition(int armCount)
    {
        var arms = Enumerable.Range(0, armCount).Select(i => $"arm-{i}").ToArray();
        var counts = new Dictionary<string, int>();
        foreach (var arm in arms)
        {
            counts[arm] = 0;
        }

        // Id riproducibili: con Guid.NewGuid() e tolleranza del 5% (circa una deviazione standard) il test falliva a caso.
        var random = new Random(20260820);
        var bytes = new byte[16];
        for (var i = 0; i < 1000; i++)
        {
            random.NextBytes(bytes);
            var assigned = ArmAssigner.Assign(new Guid(bytes), "ricerca-01", arms);
            counts[assigned]++;
        }

        var expected = 1000.0 / armCount;
        var tolerance = expected * 0.10;
        foreach (var (arm, count) in counts)
        {
            Assert.True(Math.Abs(count - expected) <= tolerance, $"Braccio '{arm}': {count} assegnazioni, atteso {expected} ± {tolerance}.");
        }
    }
}
