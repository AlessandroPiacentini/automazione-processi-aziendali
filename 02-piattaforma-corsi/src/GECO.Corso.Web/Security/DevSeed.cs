using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using GECO.Corso.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Web.Security;

/// <summary>
/// SOLO sviluppo locale (`Dev:SeedDemo=true`): importa le lezioni già caricate, le pubblica e crea due studenti di prova
/// con un po' di avanzamento, per vedere l'interfaccia come la vedrà chi compra. Non gira mai in produzione.
/// </summary>
public static class DevSeed
{
    public const string PasswordDemo = "Demo-password-2026";

    public static async Task RunAsync(IServiceProvider sp)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CorsoDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Studente>>();
        var import = scope.ServiceProvider.GetRequiredService<ImportService>();
        var ora = DateTime.UtcNow;

        var scan = await import.ScanAsync();
        await import.ApplyAsync(scan.Where(r => r.Stato is StatoImport.Nuova or StatoImport.Aggiornata).Select(r => r.Numero));
        foreach (var l in await db.Lezioni.Where(l => l.CartellaHls != null && !l.Pubblicata).ToListAsync())
        {
            l.Pubblicata = true;
            l.Descrizione ??= "Una lezione pratica, con gli appunti in PDF da scaricare.";
        }
        // Due lezioni di piano Avanzato pubblicate (senza video) per vedere come appaiono bloccate a chi ha il Base.
        foreach (var l in await db.Lezioni.Where(l => (l.Numero == "3.1" || l.Numero == "3.3") && !l.Pubblicata).ToListAsync())
            l.Pubblicata = true;
        await db.SaveChangesAsync();

        async Task<Studente> Crea(string email, string nome, Piano piano)
        {
            var s = await users.FindByEmailAsync(email);
            if (s is not null) return s;
            s = Studente.Create(email, nome, piano, ora);
            s.EmailConfirmed = true;
            s.InvitoAccettatoIl = ora;
            await users.CreateAsync(s, PasswordDemo);
            return s;
        }

        var admin = await Crea("admin@demo.test", "Alessandro Admin", Piano.Pro);
        if (!await users.IsInRoleAsync(admin, AdminSeeder.RuoloAdmin)) await users.AddToRoleAsync(admin, AdminSeeder.RuoloAdmin);

        var basic = await Crea("base@demo.test", "Giulia Marchetti", Piano.Base);
        await Crea("avanzato@demo.test", "Marco Bellini", Piano.Avanzato);

        if (!await db.Avanzamenti.AnyAsync(a => a.StudenteId == basic.Id))
        {
            var lezioni = await db.Lezioni.Where(l => l.Pubblicata).OrderBy(l => l.Ordine).Take(4).ToListAsync();
            for (var i = 0; i < lezioni.Count; i++)
            {
                var l = lezioni[i];
                var av = Avanzamento.Create(basic.Id, l.Id, ora.AddHours(-i));
                var dur = l.DurataSecondi ?? 600;
                av.SecondiVisti = i < 2 ? dur : dur / 3;
                av.UltimaPosizione = av.SecondiVisti;
                if (i < 2) av.CompletataIl = ora.AddHours(-i);
                db.Avanzamenti.Add(av);
            }
            await db.SaveChangesAsync();
        }
    }
}
