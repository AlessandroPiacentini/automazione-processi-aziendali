using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Infrastructure.Seeding;

/// <summary>
/// Catalogo iniziale del corso. Idempotente: inserisce solo ciò che manca
/// e non modifica mai righe esistenti (titoli e piani si correggono dall'admin).
/// Tutte le lezioni partono NON pubblicate.
/// Non incluse perché tolte: 0.2, 2.5, 4.4, 5.4, 6.4, P.4.
/// </summary>
public static class CatalogoSeed
{
    public static readonly (string Codice, string Titolo)[] Moduli =
    [
        ("0", "Introduzione"),
        ("W", "Webinar"),
        ("1", "Fondamenta"),
        ("2", "Agenti"),
        ("3", "Integrazioni"),
        ("4", "Produzione"),
        ("P", "Il primo cliente"),
        ("5", "Consulenza"),
        ("V", "Vendita avanzata"),
        ("6", "Tecnico avanzato"),
    ];

    public static readonly (string Numero, string Titolo, Piano Minimo)[] Lezioni =
    [
        ("0.1", "Il corso e le strade", Piano.Base),
        ("W.1", "Webinar del 24 novembre", Piano.Starter),
        ("W.2", "Webinar del 25 novembre", Piano.Starter),
        ("1.1", "Modelli AI e tipi", Piano.Starter),
        ("1.2", "Prompt", Piano.Starter),
        ("1.3", "Claude Code, il primo progetto", Piano.Starter),
        ("1.4", "Fondamenti web, HTTP e API", Piano.Starter),
        ("1.5", "Git base", Piano.Starter),
        ("1.6", "Python e API in pratica", Piano.Starter),
        ("1.7", "Salvare i dati", Piano.Starter),
        ("1.8", "Cloud o on-prem", Piano.Starter),
        ("2.1", "Pipeline o workflow agentico", Piano.Starter),
        ("2.2", "Tool calling", Piano.Starter),
        ("2.3", "Memoria", Piano.Starter),
        ("2.4", "Da chat ad applicazione vera", Piano.Starter),
        ("3.1", "Email", Piano.Avanzato),
        ("3.2", "Il chatbot chiede a Giulia su Telegram", Piano.Base),
        ("3.3", "Leggere file", Piano.Avanzato),
        ("3.4", "Automazione email → foglio", Piano.Avanzato),
        ("4.1", "MCP", Piano.Avanzato),
        ("4.2", "Sicurezza: segreti e prompt injection", Piano.Base),
        // 4.3 rimandata il 23/11/2026 (il deploy avrà lezioni dedicate): resta bozza non pubblicata. 4.5 tolta il 19/11/2026.
        ("4.3", "Deploy con Docker", Piano.Base),
        ("P.1", "Panoramica e nicchie", Piano.Base),
        ("P.2", "Outreach a freddo", Piano.Base),
        ("P.3", "Demo e call di vendita", Piano.Base),
        ("5.1", "Analisi dei requisiti", Piano.Avanzato),
        ("5.2", "Progettazione e costi", Piano.Avanzato),
        // 5.3 confluisce nella V.3; 5.4 non si registra (è la fonte del modulo Il primo cliente).
        ("5.5", "Consegna e canone", Piano.Avanzato),
        ("V.1", "Offerta e prezzo a valore", Piano.Avanzato),
        ("V.2", "Obiezioni e trattativa", Piano.Avanzato),
        ("V.3", "Proposta scritta e chiusura", Piano.Avanzato),
        ("V.4", "Da un cliente a dieci", Piano.Avanzato),
        ("6.1", "Multi-agente", Piano.Avanzato),
        ("6.2", "Valutare gli agenti, test e monitoraggio", Piano.Avanzato),
        ("6.3", "Modelli locali e fine-tuning", Piano.Avanzato),
        ("6.5", "Panoramica linguaggi e framework", Piano.Avanzato),
    ];

    public static async Task SeedAsync(CorsoDbContext db, CancellationToken ct = default)
    {
        var moduli = await db.Moduli.ToDictionaryAsync(m => m.Codice, ct);
        for (var i = 0; i < Moduli.Length; i++)
        {
            var (codice, titolo) = Moduli[i];
            if (moduli.ContainsKey(codice)) continue;
            // Un modulo nuovo va subito dopo quello che lo precede nell'elenco (se c'è già): così in un database esistente
            // ("... 5, 6") il modulo V finisce tra 5 e 6 senza toccare l'ordine scelto dall'admin per gli altri.
            var prec = Moduli.Take(i).Select(x => x.Codice).Reverse().Select(c => moduli.GetValueOrDefault(c)).FirstOrDefault(x => x is not null);
            var posto = (prec?.Ordine ?? 0) + 1;
            foreach (var altro in moduli.Values.Where(x => x.Ordine >= posto)) altro.Ordine++;
            var m = Modulo.Create(codice, titolo, posto);
            db.Moduli.Add(m);
            moduli[codice] = m;
        }

        var esistenti = (await db.Lezioni.Select(l => l.Numero).ToListAsync(ct)).ToHashSet();
        var ordine = 0;
        foreach (var (numero, titolo, minimo) in Lezioni)
        {
            ordine++;
            if (esistenti.Contains(numero)) continue;
            var codiceModulo = numero[..numero.IndexOf('.')];
            db.Lezioni.Add(Lezione.Create(moduli[codiceModulo], numero, titolo, minimo, ordine));
        }

        await db.SaveChangesAsync(ct);
    }
}
