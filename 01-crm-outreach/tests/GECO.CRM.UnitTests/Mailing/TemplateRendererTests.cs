using GECO.CRM.Domain.Entities;
using GECO.CRM.Domain.Enums;
using GECO.CRM.Infrastructure.Mailing;

namespace GECO.CRM.UnitTests.Mailing;

public class TemplateRendererTests
{
    [Fact]
    public void Render_SubstitutesPlaceholders_InSubjectAndBody()
    {
        var template = EmailTemplate.Create(
            "ricerca-01",
            "{{Saluto}} una domanda per {{Company}}",
            "<p>{{Saluto}}</p><p>Scrivo a {{FullName}} ({{Role}}) di {{Company}}.</p>",
            "decisori",
            TemplateVariant.Vertici);
        var contact = Contact.Create("Alfafinance", "Tommaso Verdini", "Responsabile AML e Compliance", "factoring", ContactSource.LinkedIn);

        var rendered = TemplateRenderer.Render(template, contact, $"https://crm.example.com/unsubscribe/{contact.Id}");

        Assert.Equal("Buongiorno Tommaso, una domanda per Alfafinance", rendered.Subject);
        Assert.Contains("Scrivo a Tommaso Verdini (Responsabile AML e Compliance) di Alfafinance.", rendered.HtmlBody);
    }

    [Fact]
    public void Render_UsesOnlyFirstNameInSaluto_NotFullName()
    {
        var template = EmailTemplate.Create("t", "{{Saluto}}", "<p>{{Saluto}}</p>", "seg", TemplateVariant.Vertici);
        var contact = Contact.Create("Banca Esempio", "Gianluca Neri", "CFO", "credito", ContactSource.LinkedIn);

        var rendered = TemplateRenderer.Render(template, contact, $"https://crm.example.com/unsubscribe/{contact.Id}");

        Assert.Equal("Buongiorno Gianluca,", rendered.Subject);
    }

    [Fact]
    public void Render_AlwaysAppendsUnsubscribeFooter_RegardlessOfTemplateContent()
    {
        var template = EmailTemplate.Create("t", "Oggetto", "<p>Corpo senza alcun riferimento al footer.</p>", "seg", TemplateVariant.Operations);
        var contact = Contact.Create("Betacredit", "Giulio Marini", "Direttore Amministrativo", "factoring", ContactSource.RicercaMail);
        var unsubscribeUrl = $"https://crm.example.com/unsubscribe/{contact.Id}";

        var rendered = TemplateRenderer.Render(template, contact, unsubscribeUrl);

        Assert.Contains(unsubscribeUrl, rendered.HtmlBody);
        Assert.Contains("GE.CO. Group", rendered.HtmlBody);
        Assert.Contains(unsubscribeUrl, rendered.PlainTextBody); // il footer passa anche per HtmlToPlainText
    }

    [Fact]
    public void Render_MissingFullName_UsesGenericSaluto()
    {
        var template = EmailTemplate.Create("t", "{{Saluto}}", "<p>{{Saluto}}</p>", "seg", TemplateVariant.It);
        var contact = Contact.Create(null, "placeholder", null, null, ContactSource.RicercaMail);
        // Create richiede un fullName non vuoto; il renderer deve comunque gestire un FullName
        // che diventa whitespace-only in seguito (es. correzione manuale via UI/API).
        contact.FullName = " ";

        var rendered = TemplateRenderer.Render(template, contact, "https://crm.example.com/unsubscribe/00000000-0000-0000-0000-000000000000");

        Assert.Equal("Buongiorno,", rendered.Subject);
    }

    [Fact]
    public void HtmlToPlainText_StripsTagsAndDecodesEntities()
    {
        var html = "<p>Ciao <strong>Mario</strong>,<br/>come va?</p><p>Grazie &amp; a presto &mdash; team</p>";

        var text = TemplateRenderer.HtmlToPlainText(html);

        Assert.Equal("Ciao Mario,\ncome va?\n\nGrazie & a presto — team", text);
    }

    [Fact]
    public void HtmlToPlainText_CollapsesExcessiveBlankLines()
    {
        var html = "<p>Riga uno</p><p></p><p></p><p>Riga due</p>";

        var text = TemplateRenderer.HtmlToPlainText(html);

        Assert.DoesNotContain("\n\n\n", text);
    }
}
