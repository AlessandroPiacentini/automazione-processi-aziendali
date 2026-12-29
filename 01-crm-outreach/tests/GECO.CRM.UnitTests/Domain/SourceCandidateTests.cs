using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;

namespace GECO.CRM.UnitTests.Domain;

public class SourceCandidateTests
{
    [Fact]
    public void Create_StartsNuovo()
    {
        var candidate = SourceCandidate.Create(Guid.NewGuid(), "Spedizioni Adriatiche Srl", null, null, "{}", "LinkedIn");

        Assert.Equal(CandidateStatus.Nuovo, candidate.Status);
        Assert.Null(candidate.PromotedToAziendaId);
    }

    [Fact]
    public void Create_SameNormalizedNameAndKeys_ProducesSameDedupKey()
    {
        var a = SourceCandidate.Create(Guid.NewGuid(), "Spedizioni Adriatiche Srl", null, null, "{}", "LinkedIn");
        var b = SourceCandidate.Create(Guid.NewGuid(), "Spedizioni Adriatiche S.r.l.", null, null, "{}", "SitoWeb");

        Assert.Equal(a.DedupKey, b.DedupKey);
    }

    [Fact]
    public void Create_DifferentPartitaIva_ProducesDifferentDedupKey()
    {
        var a = SourceCandidate.Create(Guid.NewGuid(), "Spedizioni Adriatiche Srl", "12345678901", null, "{}", "LinkedIn");
        var b = SourceCandidate.Create(Guid.NewGuid(), "Spedizioni Adriatiche Srl", "98765432109", null, "{}", "LinkedIn");

        Assert.NotEqual(a.DedupKey, b.DedupKey);
    }

    [Fact]
    public void MarkPromoted_SetsStatusAndAziendaId()
    {
        var candidate = SourceCandidate.Create(Guid.NewGuid(), "Spedizioni Adriatiche Srl", null, null, "{}", "LinkedIn");
        var aziendaId = Guid.NewGuid();

        candidate.MarkPromoted(aziendaId);

        Assert.Equal(CandidateStatus.Promosso, candidate.Status);
        Assert.Equal(aziendaId, candidate.PromotedToAziendaId);
    }

    [Fact]
    public void MarkDuplicate_SetsStatusAndPointsToExisting()
    {
        var candidate = SourceCandidate.Create(Guid.NewGuid(), "Spedizioni Adriatiche Srl", null, null, "{}", "LinkedIn");
        var existingAziendaId = Guid.NewGuid();

        candidate.MarkDuplicate(existingAziendaId);

        Assert.Equal(CandidateStatus.Duplicato, candidate.Status);
        Assert.Equal(existingAziendaId, candidate.PromotedToAziendaId);
    }

    [Fact]
    public void Discard_SetsStatusAndReason()
    {
        var candidate = SourceCandidate.Create(Guid.NewGuid(), "Spedizioni Adriatiche Srl", null, null, "{}", "LinkedIn");

        candidate.Discard("fuori target");

        Assert.Equal(CandidateStatus.Scartato, candidate.Status);
        Assert.Equal("fuori target", candidate.DiscardReason);
    }

    [Fact]
    public void MarkPromoted_AlreadyNotNuovo_Throws()
    {
        var candidate = SourceCandidate.Create(Guid.NewGuid(), "Spedizioni Adriatiche Srl", null, null, "{}", "LinkedIn");
        candidate.Discard("motivo");

        Assert.Throws<InvalidOperationException>(() => candidate.MarkPromoted(Guid.NewGuid()));
    }
}
