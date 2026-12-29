using GECO.Corso.Domain.Entities;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace GECO.Corso.Web.Services;

/// <summary>Il PDF dell'attestato: pagina orizzontale col nome, poi le competenze. Usa il font incluso in QuestPDF.</summary>
public static class AttestatoPdf
{
    private const string Blu = "#1F4E8C", Notte = "#0B1730", Grigio = "#5B6B82";

    public static byte[] Genera(Attestato a, string urlVerifica) => Document.Create(doc =>
    {
        doc.Page(p =>
        {
            p.Size(PageSizes.A4.Landscape());
            p.Margin(36);
            p.DefaultTextStyle(t => t.FontSize(12).FontColor(Notte).DisableFontFeature(FontFeatures.StandardLigatures));
            p.Content().Border(2).BorderColor(Blu).Padding(40).Column(c =>
            {
                c.Item().AlignCenter().Text("GE.CO. Group Sagl").FontSize(13).FontColor(Grigio);
                c.Item().PaddingTop(28).AlignCenter().Text("Attestato di completamento").FontSize(34).Bold().FontColor(Blu);
                c.Item().PaddingTop(30).AlignCenter().Text("Si attesta che").FontColor(Grigio);
                c.Item().PaddingTop(8).AlignCenter().Text(a.Nome).FontSize(30).Bold();
                c.Item().PaddingTop(14).AlignCenter().Text($"ha completato il corso Italian AI Specialist, percorso {a.Piano}.").FontSize(15);
                c.Item().PaddingTop(6).AlignCenter().Text("Le competenze del percorso sono elencate nelle pagine seguenti.").FontColor(Grigio);
                c.Item().PaddingTop(54).Row(r =>
                {
                    r.RelativeItem().Column(k =>
                    {
                        k.Item().Text($"Chiasso, {Fmt.Giorno(a.EmessoIl)}");
                        k.Item().PaddingTop(4).Text("Alessandro Piacentini, docente").FontColor(Grigio);
                    });
                    r.RelativeItem().AlignRight().Column(k =>
                    {
                        k.Item().AlignRight().Text($"Codice di verifica {a.Codice}");
                        k.Item().PaddingTop(4).AlignRight().Text(urlVerifica).FontSize(10).FontColor(Grigio);
                    });
                });
            });
        });

        doc.Page(p =>
        {
            p.Size(PageSizes.A4);
            p.Margin(48);
            p.DefaultTextStyle(t => t.FontSize(11).FontColor(Notte).DisableFontFeature(FontFeatures.StandardLigatures));
            p.Header().PaddingBottom(16).Column(c =>
            {
                c.Item().Text("Competenze acquisite").FontSize(22).Bold().FontColor(Blu);
                c.Item().PaddingTop(4).Text($"{a.Nome} · Italian AI Specialist, percorso {a.Piano}").FontColor(Grigio);
            });
            p.Content().Column(c =>
            {
                static void Voce(IContainer box, string testo) => box.PaddingTop(3).Row(r =>
                {
                    r.ConstantItem(14).Text("•").FontColor(Blu);
                    r.RelativeItem().Text(testo);
                });
                foreach (var m in a.Competenze)
                {
                    // il titolo del modulo sta sempre insieme alla sua prima voce, mai da solo a fondo pagina
                    c.Item().ShowEntire().PaddingTop(12).Column(k =>
                    {
                        k.Item().Text(m.Modulo).FontSize(13).Bold();
                        if (m.Voci.Count > 0) Voce(k.Item(), m.Voci[0]);
                    });
                    foreach (var v in m.Voci.Skip(1)) Voce(c.Item(), v);
                }
            });
            p.Footer().PaddingTop(10).Text($"Attestato di completamento di un corso, non è un titolo di studio né una certificazione ufficiale. Codice {a.Codice}.").FontSize(8).FontColor(Grigio);
        });
    }).GeneratePdf();
}
