using System.Text;
using GECO.Corso.Domain.Entities;

namespace GECO.Corso.Domain;

/// <summary>
/// Formato di testo con cui l'admin legge e corregge le domande di una lezione:
/// <c>? domanda</c>, <c>+ risposta giusta</c>, <c>- risposta sbagliata</c>, <c>&gt; spiegazione</c>.
/// </summary>
public static class TestoDomande
{
    public static string Scrivi(IEnumerable<DomandaTest> domande)
    {
        var b = new StringBuilder();
        foreach (var d in domande.OrderBy(x => x.Ordine))
        {
            b.Append("? ").AppendLine(d.Testo);
            for (var i = 0; i < d.Opzioni.Count; i++) b.Append(i == d.Corretta ? "+ " : "- ").AppendLine(d.Opzioni[i]);
            if (!string.IsNullOrWhiteSpace(d.Spiegazione)) b.Append("> ").AppendLine(d.Spiegazione);
            b.AppendLine();
        }
        return b.ToString().TrimEnd();
    }

    /// <summary>Un testo vuoto significa «nessun test». Con un errore non si salva nulla.</summary>
    public static (List<DomandaTest> Domande, string? Errore) Leggi(string? testo, Guid lezioneId)
    {
        var domande = new List<DomandaTest>();
        var giuste = new List<int>();
        var n = 0;
        foreach (var riga in (testo ?? "").Split('\n'))
        {
            n++;
            var r = riga.Trim();
            if (r.Length == 0) continue;
            var (segno, resto) = (r[0], r[1..].Trim());
            if (resto.Length == 0 || segno is not ('?' or '+' or '-' or '>')) return ([], $"Riga {n}: inizia con ?, +, - o > seguito dal testo.");
            if (segno == '?')
            {
                domande.Add(new DomandaTest { LezioneId = lezioneId, Ordine = domande.Count + 1, Testo = resto });
                giuste.Add(0);
                continue;
            }
            if (domande.Count == 0) return ([], $"Riga {n}: prima delle risposte serve una domanda (?).");
            var d = domande[^1];
            if (segno == '>') { d.Spiegazione = resto; continue; }
            if (segno == '+') { d.Corretta = d.Opzioni.Count; giuste[^1]++; }
            d.Opzioni.Add(resto);
        }
        for (var i = 0; i < domande.Count; i++)
        {
            if (domande[i].Opzioni.Count < 2) return ([], $"Domanda {i + 1}: servono almeno due risposte.");
            if (giuste[i] != 1) return ([], $"Domanda {i + 1}: segna con + esattamente una risposta giusta.");
        }
        return (domande, null);
    }
}
