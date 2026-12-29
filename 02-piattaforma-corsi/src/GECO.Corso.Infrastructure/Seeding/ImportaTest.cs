using System.Text.Json;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Infrastructure.Seeding;

public record DomandaSorgente(string Testo, string Giusta, List<string> Sbagliate, string? Spiegazione);
public record LezioneSorgente(List<string> Competenze, List<DomandaSorgente> Domande);

/// <summary>
/// Carica domande e competenze delle lezioni dal file incluso nell'app. Aggiunge solo ciò che manca, quindi si può
/// ripetere senza toccare le correzioni fatte dall'admin. Le lezioni si riconoscono dalla cartella dei file, che non cambia.
/// </summary>
public static class ImportaTest
{
    public static Dictionary<string, LezioneSorgente> Sorgente()
    {
        var a = typeof(ImportaTest).Assembly;
        using var s = a.GetManifestResourceStream(a.GetManifestResourceNames().Single(n => n.EndsWith("test-lezioni.json")))!;
        return JsonSerializer.Deserialize<Dictionary<string, LezioneSorgente>>(s, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    /// <summary>La risposta giusta non sta sempre nello stesso posto, ma la posizione è stabile da un'importazione all'altra.</summary>
    public static (List<string> Opzioni, int Corretta) Disponi(DomandaSorgente d, int indice)
    {
        var posizione = (int)((uint)(d.Testo.Aggregate(17, (h, c) => unchecked(h * 31 + c)) + indice) % (uint)(d.Sbagliate.Count + 1));
        var opzioni = d.Sbagliate.ToList();
        opzioni.Insert(posizione, d.Giusta);
        return (opzioni, posizione);
    }

    public static async Task<(int Lezioni, int Domande, List<string> NonTrovate)> EseguiAsync(CorsoDbContext db, CancellationToken ct = default)
    {
        var lezioni = await db.Lezioni.ToListAsync(ct);
        var conDomande = (await db.Domande.Select(d => d.LezioneId).Distinct().ToListAsync(ct)).ToHashSet();
        int quante = 0, domande = 0;
        var mancanti = new List<string>();
        foreach (var (cartella, t) in Sorgente())
        {
            var l = lezioni.FirstOrDefault(x => x.Cartella == cartella);
            if (l is null) { mancanti.Add(cartella); continue; }
            // Competenze non nulle (anche vuote) = lezione già importata o sistemata dall'admin: non si tocca, nemmeno se il test è stato tolto.
            if (l.Competenze is not null || conDomande.Contains(l.Id)) continue;
            l.Competenze = string.Join('\n', t.Competenze);
            for (var i = 0; i < t.Domande.Count; i++)
            {
                var d = t.Domande[i];
                var (opzioni, corretta) = Disponi(d, i);
                db.Domande.Add(new DomandaTest { LezioneId = l.Id, Ordine = i + 1, Testo = d.Testo, Opzioni = opzioni, Corretta = corretta, Spiegazione = d.Spiegazione });
                domande++;
            }
            quante++;
        }
        await db.SaveChangesAsync(ct);
        return (quante, domande, mancanti);
    }
}
