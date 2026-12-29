using GECO.Omni.Workforce.Orchestration.Gateway;
using Xunit;

namespace GECO.Omni.Workforce.Orchestration.Tests;

public sealed class ReadabilityTests
{
    [Fact]
    public void LongSingleParagraphIsSplitInShortParagraphs()
    {
        var text = "Sir, il reparto è operativo. Ho passato l'analisi al Project Manager. Non è ancora arrivato alcun esito. Non voglio inventare un elenco dei progetti. Le scriverà appena pronto. Posso sollecitarlo se preferisce, ma servirà qualche minuto in più.";
        var result = MessageFormatter.Breathe(text);
        Assert.Contains("\n\n", result);
        Assert.Equal(text, result.Replace("\n\n", " "));
    }

    [Fact]
    public void ShortOrAlreadyStructuredTextIsUntouched()
    {
        Assert.Equal("Fatto, Sir.", MessageFormatter.Breathe("Fatto, Sir."));
        var structured = new string('a', 100) + "\n" + new string('b', 200);
        Assert.Equal(structured, MessageFormatter.Breathe(structured));
    }
}
