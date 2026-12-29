using GECO.Corso.Domain;
using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using GECO.Corso.Web.Billing;
using GECO.Corso.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Web.Services;

public record StudenteRiga(Guid Id, string Nome, string Email, Piano Piano, StatoStudente Stato,
    DateTime CreatoIl, DateTime? UltimoAccesso, DateTime? InvitoAccettatoIl, bool Admin, bool SoloModuli = false, string Moduli = "");

public record ModuloScelta(Guid Id, string Codice, string Titolo);

public record ProvaRiga(Guid Id, Guid StudenteId, string Studente, string Numero, string Titolo, int Giuste, int Totale, DateTime SvoltaIl);

public record LezioneTestRiga(Guid Id, string Numero, string Titolo, int Domande);

public record StudenteDettaglio(Studente Studente, List<(string Numero, string Titolo, int SecondiVisti, bool Completata, DateTime Aggiornato)> Lezioni, List<Evento> Eventi);

public record LezioneAdminRiga(Guid Id, string ModuloCodice, string Numero, string Titolo, string? Descrizione, Piano PianoMinimo,
    bool Pubblicata, bool HaVideo, int? DurataSecondi, int Allegati);

public record AttivitaVista(
    List<(string Nome, string Email, DateTime? Ultimo, string Motivo)> Fermi,
    List<(string Numero, string Titolo, int Studenti)> PiuViste,
    List<(string Nome, string Numero, string Titolo, int Secondi, DateTime Aggiornato)> Abbandoni);

public record KpiVista(int AttiviBase, int AttiviAvanzato, int AttiviPro, int Sospesi, int InvitiPendenti, int Fermi7Giorni, int LezioniPubblicate, int LezioniTotali, int PagamentiDaRivedere = 0);

public record TentativoRiga(Guid Id, TipoTentativo Tipo, string? Email, Piano? Piano, long ImportoCentesimi, string Valuta, string? Metodo, string? Motivo,
    DateTime AvvenutoIl, DateTime? RisoltoIl, bool Gestito);

public record PagamentoRiga(Guid Id, string Email, TipoPagamento Tipo, Piano? Piano, decimal? Ore, long ImportoCentesimi, long ListinoCentesimi,
    long ScontoCentesimi, string Valuta, string? Metodo, StatoPagamento Stato, DateTime? PagatoIl, DateTime CreatoIl, bool DaRivedere, string? Nota, string? NotaSconto, int? RataNumero = null, int? RateTotali = null, string? FatturaNumero = null, string? FatturaErrore = null)
{
    /// <summary>Cosa ha comprato: «Piano Avanzato» oppure «Consulenza 2 ore».</summary>
    public string Cosa => Tipo switch
    {
        TipoPagamento.Consulenza => $"Consulenza {GECO.Corso.Web.Billing.OrdineCalcolo.Ore(Ore ?? 0)}",
        TipoPagamento.Misto => $"Piano {Piano} + consulenza {GECO.Corso.Web.Billing.OrdineCalcolo.Ore(Ore ?? 0)}",
        TipoPagamento.Rate => $"Piano {Piano}, rata {RataNumero}/{RateTotali}",
        TipoPagamento.Saldo => $"Piano {Piano}, saldo del residuo",
        _ => $"Piano {Piano}",
    };
}

public record AbbonamentoRiga(Guid Id, string Email, Piano Piano, int RatePagate, int RateTotali, long RataCentesimi, string Valuta,
    StatoAbbonamento Stato, DateTime? UltimoPagamentoIl, bool DaRivedere, string? Nota, string? StripeSubscriptionId = null);

/// <summary>
/// Operazioni del pannello admin. Ogni metodo apre il proprio scope DI: le pagine admin vivono in un circuito
/// SignalR lungo e non devono tenere un DbContext aperto per tutta la sessione.
/// </summary>
public class AdminService(IServiceScopeFactory scopes, TimeProvider time)
{
    private DateTime Adesso => time.GetUtcNow().UtcDateTime;

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, CorsoDbContext, Task<T>> f)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await f(scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<CorsoDbContext>());
    }

    // ---------- studenti ----------

    public Task<List<StudenteRiga>> ListaStudentiAsync(Piano? piano, StatoStudente? stato, string? testo) => InScopeAsync(async (sp, db) =>
    {
        var admins = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where r.Name == "Admin" select ur.UserId).ToListAsync();
        var q = db.Users.AsNoTracking().AsQueryable();
        if (piano is not null) q = q.Where(u => u.Piano == piano && !u.SoloModuli);
        if (stato is not null) q = q.Where(u => u.Stato == stato);
        if (!string.IsNullOrWhiteSpace(testo))
        {
            var t = testo.Trim().ToLower();
            q = q.Where(u => u.Email!.ToLower().Contains(t) || u.Nome.ToLower().Contains(t));
        }
        var righe = await q.Include(u => u.Moduli).OrderBy(u => u.Nome).ToListAsync();
        var codici = await db.Moduli.AsNoTracking().OrderBy(m => m.Ordine).Select(m => new { m.Id, m.Codice }).ToListAsync();
        return righe.Select(u => new StudenteRiga(u.Id, u.Nome, u.Email ?? "", u.Piano, u.Stato, u.CreatoIl, u.UltimoAccesso, u.InvitoAccettatoIl, admins.Contains(u.Id),
            u.SoloModuli, string.Join(", ", codici.Where(c => u.Moduli.Any(m => m.ModuloId == c.Id)).Select(c => c.Codice)))).ToList();
    });

    public Task<List<ModuloScelta>> ElencoModuliAsync() => InScopeAsync((sp, db) =>
        db.Moduli.AsNoTracking().OrderBy(m => m.Ordine).Select(m => new ModuloScelta(m.Id, m.Codice, m.Titolo)).ToListAsync());

    /// <summary>Con <paramref name="soloModuli"/> l'accesso non ha un piano: vede solo quei moduli, per intero.</summary>
    public Task<(InviteResult? Esito, string? Errore)> CreaStudenteAsync(string email, string nome, Piano piano, IReadOnlyCollection<Guid>? soloModuli = null) => InScopeAsync(async (sp, db) =>
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(nome)) return ((InviteResult?)null, (string?)"Inserisci email e nome.");
        if (soloModuli is { Count: 0 }) return (null, "Scegli almeno un modulo.");
        var (r, esito) = await sp.GetRequiredService<InviteService>().CreateStudentAsync(email, nome, piano, soloModuli);
        return r is null
            ? (null, string.Join(" ", esito.Errors.Select(e => e.Code is "DuplicateEmail" or "DuplicateUserName" ? "Esiste già uno studente con questa email." : e.Description)))
            : (r, null);
    });

    public Task<InviteResult?> ReinviaInvitoAsync(Guid id) => InScopeAsync((sp, db) => sp.GetRequiredService<InviteService>().ResendAsync(id));

    public Task<string?> CambiaPianoAsync(Guid id, Piano piano) => InScopeAsync(async (sp, db) =>
    {
        var s = await db.Users.Include(u => u.Moduli).FirstOrDefaultAsync(u => u.Id == id);
        if (s is null) return "Studente non trovato.";
        if (s.Piano == piano && !s.SoloModuli) return null;
        var prima = s.SoloModuli ? "moduli scelti" : s.Piano.ToString();
        s.SoloModuli = false;
        s.Moduli.Clear();
        s.Piano = piano;
        db.Eventi.Add(Evento.Create(TipoEvento.PianoCambiato, Adesso, id, dettaglio: $"{prima} -> {piano}"));
        await db.SaveChangesAsync();
        LessonAccessService.Invalida();
        return null;
    });

    /// <summary>Toglie il piano e lascia solo i moduli indicati. Per non far vedere nulla si sospende lo studente.</summary>
    public Task<string?> ImpostaModuliAsync(Guid id, IReadOnlyCollection<Guid> moduli) => InScopeAsync(async (sp, db) =>
    {
        if (moduli.Count == 0) return "Scegli almeno un modulo. Per togliere l'accesso usa «Sospendi».";
        var users = sp.GetRequiredService<UserManager<Studente>>();
        var s = await db.Users.Include(u => u.Moduli).FirstOrDefaultAsync(u => u.Id == id);
        if (s is null) return "Studente non trovato.";
        if (await users.IsInRoleAsync(s, "Admin")) return "Un amministratore vede sempre tutto.";
        var prima = s.SoloModuli ? "moduli scelti" : s.Piano.ToString();
        db.AccessiModuli.RemoveRange(s.Moduli);
        await db.SaveChangesAsync();   // prima si tolgono le righe vecchie: la chiave è (studente, modulo)
        s.LimitaAiModuli(moduli);
        db.AccessiModuli.AddRange(s.Moduli);
        var codici = await db.Moduli.AsNoTracking().Where(m => moduli.Contains(m.Id)).OrderBy(m => m.Ordine).Select(m => m.Codice).ToListAsync();
        db.Eventi.Add(Evento.Create(TipoEvento.PianoCambiato, Adesso, id, dettaglio: $"{prima} -> moduli {string.Join(", ", codici)}"));
        await db.SaveChangesAsync();
        LessonAccessService.Invalida();
        return null;
    });

    public Task<string?> ImpostaStatoAsync(Guid id, StatoStudente stato) => InScopeAsync(async (sp, db) =>
    {
        var users = sp.GetRequiredService<UserManager<Studente>>();
        var s = await users.FindByIdAsync(id.ToString());
        if (s is null) return "Studente non trovato.";
        if (stato == StatoStudente.Sospeso && await users.IsInRoleAsync(s, "Admin")) return "Un amministratore non si può sospendere da qui.";
        if (s.Stato == stato) return null;
        s.Stato = stato;
        await users.UpdateAsync(s);
        if (stato == StatoStudente.Sospeso) await users.UpdateSecurityStampAsync(s); // chiude le sessioni entro 1 minuto
        db.Eventi.Add(Evento.Create(stato == StatoStudente.Sospeso ? TipoEvento.Sospeso : TipoEvento.Riattivato, Adesso, id));
        await db.SaveChangesAsync();
        LessonAccessService.Invalida();
        return null;
    });

    public Task SalvaNoteAsync(Guid id, string? note) => InScopeAsync(async (sp, db) =>
    {
        var s = await db.Users.FirstOrDefaultAsync(u => u.Id == id);
        if (s is null) return 0;
        s.NoteAdmin = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(2000, note.Trim().Length)];
        await db.SaveChangesAsync();
        return 0;
    });

    public Task<StudenteDettaglio?> DettaglioStudenteAsync(Guid id) => InScopeAsync(async (sp, db) =>
    {
        var s = await db.Users.AsNoTracking().Include(u => u.Moduli).FirstOrDefaultAsync(u => u.Id == id);
        if (s is null) return null;
        var lezioni = await (from a in db.Avanzamenti.AsNoTracking()
                             join l in db.Lezioni.AsNoTracking() on a.LezioneId equals l.Id
                             where a.StudenteId == id
                             orderby l.Ordine
                             select new { l.Numero, l.Titolo, a.SecondiVisti, Completata = a.CompletataIl != null, a.AggiornatoIl }).ToListAsync();
        var eventi = await db.Eventi.AsNoTracking().Where(e => e.StudenteId == id).OrderByDescending(e => e.Quando).Take(30).ToListAsync();
        return new StudenteDettaglio(s, lezioni.Select(x => (x.Numero, x.Titolo, x.SecondiVisti, x.Completata, x.AggiornatoIl)).ToList(), eventi);
    });

    // ---------- contenuti ----------

    public Task<List<LezioneAdminRiga>> ElencoLezioniAsync() => InScopeAsync(async (sp, db) =>
    {
        var righe = await db.Lezioni.AsNoTracking().Include(l => l.Modulo).Include(l => l.Allegati)
            .OrderBy(l => l.Modulo!.Ordine).ThenBy(l => l.Ordine).ToListAsync();
        return righe.Select(l => new LezioneAdminRiga(l.Id, l.Modulo!.Codice, l.Numero, l.Titolo, l.Descrizione, l.PianoMinimo,
            l.Pubblicata, l.HaVideo, l.DurataSecondi, l.Allegati.Count)).ToList();
    });

    public Task<string?> SalvaLezioneAsync(Guid id, string titolo, string? descrizione, Piano pianoMinimo, bool pubblicata) => InScopeAsync(async (sp, db) =>
    {
        if (string.IsNullOrWhiteSpace(titolo)) return "Il titolo non può essere vuoto.";
        var l = await db.Lezioni.FirstOrDefaultAsync(x => x.Id == id);
        if (l is null) return "Lezione non trovata.";
        l.Titolo = titolo.Trim();
        l.Descrizione = string.IsNullOrWhiteSpace(descrizione) ? null : descrizione.Trim();
        l.PianoMinimo = pianoMinimo;
        l.Pubblicata = pubblicata;
        await db.SaveChangesAsync();
        LessonAccessService.Invalida();
        return null;
    });

    // ---------- test e attestati ----------

    /// <summary>I test consegnati, dal più recente; di tutti oppure di uno studente.</summary>
    public Task<List<ProvaRiga>> ProveAsync(Guid? studenteId = null, int quante = 200) => InScopeAsync(async (sp, db) =>
        await (from p in db.ProveTest.AsNoTracking()
               join s in db.Users.AsNoTracking() on p.StudenteId equals s.Id
               join l in db.Lezioni.AsNoTracking() on p.LezioneId equals l.Id
               where studenteId == null || p.StudenteId == studenteId
               orderby p.SvoltaIl descending
               select new ProvaRiga(p.Id, s.Id, s.Nome, l.Numero, l.Titolo, p.Giuste, p.Totale, p.SvoltaIl)).Take(quante).ToListAsync());

    public Task<ProvaTest?> ProvaAsync(Guid id) => InScopeAsync((sp, db) => db.ProveTest.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id));

    public Task<List<Attestato>> AttestatiAsync(Guid studenteId) => InScopeAsync((sp, db) =>
        db.Attestati.AsNoTracking().Where(a => a.StudenteId == studenteId).OrderByDescending(a => a.EmessoIl).ToListAsync());

    public Task<List<LezioneTestRiga>> LezioniTestAsync() => InScopeAsync(async (sp, db) =>
    {
        var conteggi = await db.Domande.GroupBy(d => d.LezioneId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N);
        var lezioni = await db.Lezioni.AsNoTracking().OrderBy(l => l.Modulo!.Ordine).ThenBy(l => l.Ordine).Select(l => new { l.Id, l.Numero, l.Titolo }).ToListAsync();
        return lezioni.Select(l => new LezioneTestRiga(l.Id, l.Numero, l.Titolo, conteggi.GetValueOrDefault(l.Id))).ToList();
    });

    public Task<(string Domande, string Competenze)> TestDiLezioneAsync(Guid lezioneId) => InScopeAsync(async (sp, db) =>
        (TestoDomande.Scrivi(await db.Domande.AsNoTracking().Where(d => d.LezioneId == lezioneId).ToListAsync()),
         await db.Lezioni.Where(l => l.Id == lezioneId).Select(l => l.Competenze).FirstOrDefaultAsync() ?? ""));

    /// <summary>Sostituisce domande e competenze della lezione. I test già consegnati restano com'erano.</summary>
    public Task<string?> SalvaTestAsync(Guid lezioneId, string? domande, string? competenze) => InScopeAsync(async (sp, db) =>
    {
        var l = await db.Lezioni.FirstOrDefaultAsync(x => x.Id == lezioneId);
        if (l is null) return "Lezione non trovata.";
        var (nuove, errore) = TestoDomande.Leggi(domande, lezioneId);
        if (errore is not null) return errore;
        db.Domande.RemoveRange(await db.Domande.Where(d => d.LezioneId == lezioneId).ToListAsync());
        db.Domande.AddRange(nuove);
        var voci = (competenze ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        l.Competenze = string.Join('\n', voci);   // vuoto, non nullo: l'importazione non lo rimette
        await db.SaveChangesAsync();
        return null;
    });

    // ---------- attività e KPI ----------

    public Task<KpiVista> KpiAsync() => InScopeAsync(async (sp, db) =>
    {
        var limite = Adesso.AddDays(-7);
        var attivi = db.Users.AsNoTracking().Where(u => u.Stato == StatoStudente.Attivo && u.InvitoAccettatoIl != null);
        var ultimiAvanzamenti = await db.Avanzamenti.AsNoTracking().GroupBy(a => a.StudenteId)
            .Select(g => new { Id = g.Key, Ultimo = g.Max(a => a.AggiornatoIl) }).ToDictionaryAsync(x => x.Id, x => x.Ultimo);
        var elenco = await attivi.Select(u => new { u.Id, u.UltimoAccesso, u.CreatoIl }).ToListAsync();
        var fermi = elenco.Count(u => Ultimo(u.UltimoAccesso, ultimiAvanzamenti.GetValueOrDefault(u.Id), u.CreatoIl) < limite);
        return new KpiVista(
            await attivi.CountAsync(u => u.Piano == Piano.Base && !u.SoloModuli), await attivi.CountAsync(u => u.Piano == Piano.Avanzato && !u.SoloModuli),
            await attivi.CountAsync(u => u.Piano == Piano.Pro && !u.SoloModuli),await db.Users.CountAsync(u => u.Stato == StatoStudente.Sospeso),
            await db.Users.CountAsync(u => u.InvitoAccettatoIl == null && u.Stato == StatoStudente.Attivo),
            fermi, await db.Lezioni.CountAsync(l => l.Pubblicata), await db.Lezioni.CountAsync(),
            await db.Pagamenti.CountAsync(p => p.DaRivedere));
    });

    private static DateTime Ultimo(DateTime? accesso, DateTime? avanzamento, DateTime creato)
        => new[] { accesso ?? creato, avanzamento ?? creato }.Max();

    public Task<AttivitaVista> AttivitaAsync() => InScopeAsync(async (sp, db) =>
    {
        var limite = Adesso.AddDays(-7);
        var studenti = await db.Users.AsNoTracking().Where(u => u.Stato == StatoStudente.Attivo).ToListAsync();
        var ultimi = await db.Avanzamenti.AsNoTracking().GroupBy(a => a.StudenteId)
            .Select(g => new { Id = g.Key, Ultimo = g.Max(a => a.AggiornatoIl) }).ToDictionaryAsync(x => x.Id, x => x.Ultimo);

        var fermi = new List<(string, string, DateTime?, string)>();
        foreach (var u in studenti)
        {
            if (u.InvitoAccettatoIl is null)
            {
                if (u.CreatoIl < limite) fermi.Add((u.Nome, u.Email ?? "", null, "Invito non accettato da più di 7 giorni"));
                continue;
            }
            var ultimo = Ultimo(u.UltimoAccesso, ultimi.GetValueOrDefault(u.Id), u.CreatoIl);
            if (ultimo < limite) fermi.Add((u.Nome, u.Email ?? "", ultimo, "Fermo da più di 7 giorni"));
        }

        var viste = await (from e in db.Eventi.AsNoTracking()
                           join l in db.Lezioni.AsNoTracking() on e.LezioneId equals l.Id
                           where e.Tipo == TipoEvento.VideoAperto
                           group e by new { l.Numero, l.Titolo } into g
                           select new { g.Key.Numero, g.Key.Titolo, Studenti = g.Select(x => x.StudenteId).Distinct().Count() })
            .OrderByDescending(x => x.Studenti).Take(10).ToListAsync();

        var abbandoni = await (from a in db.Avanzamenti.AsNoTracking()
                               join l in db.Lezioni.AsNoTracking() on a.LezioneId equals l.Id
                               join u in db.Users.AsNoTracking() on a.StudenteId equals u.Id
                               where a.CompletataIl == null && a.SecondiVisti > 0 && a.AggiornatoIl < limite && u.Stato == StatoStudente.Attivo
                               orderby a.AggiornatoIl
                               select new { u.Nome, l.Numero, l.Titolo, a.SecondiVisti, a.AggiornatoIl }).Take(50).ToListAsync();

        return new AttivitaVista(fermi.OrderBy(f => f.Item3).ToList(),
            viste.Select(v => (v.Numero, v.Titolo, v.Studenti)).ToList(),
            abbandoni.Select(a => (a.Nome, a.Numero, a.Titolo, a.SecondiVisti, a.AggiornatoIl)).ToList());
    });

    // ---------- pagamenti ----------

    public Task<List<PagamentoRiga>> ListaPagamentiAsync() => InScopeAsync(async (sp, db) =>
    {
        var righe = await db.Pagamenti.AsNoTracking().OrderByDescending(p => p.CreatoIl).Take(200).ToListAsync();
        return righe.Select(p => new PagamentoRiga(p.Id, p.Email, p.Tipo, p.Piano, p.Ore, p.ImportoCentesimi, p.ImportoListinoCentesimi, p.ScontoCentesimi, p.Valuta,
            p.Metodo, p.Stato, p.PagatoIl, p.CreatoIl, p.DaRivedere, p.Nota, p.NotaSconto, p.RataNumero, p.RateTotali, p.FatturaNumero, p.FatturaErrore)).ToList();
    });

    /// <summary>Tutti i pagamenti in CSV per la contabilità: separatore «;», importi con la virgola, UTF-8 con BOM (si apre bene in Excel).</summary>
    public Task<string> PagamentiCsvAsync() => InScopeAsync(async (sp, db) =>
    {
        var righe = await db.Pagamenti.AsNoTracking().OrderBy(p => p.CreatoIl).ToListAsync();
        var it = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
        static string Q(string? v)
        {
            v ??= "";
            if (v.Length > 0 && "=+-@\t\r".Contains(v[0])) v = "'" + v;          // niente formule se il testo arriva da un cliente
            return v.Contains(';') || v.Contains('"') || v.Contains('\n') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }
        string E(long c) => (c / 100m).ToString("0.00", it);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("Numero ordine;Data pagamento;Creato il;Email;Intestatario;Partita IVA;Paese;Tipo;Cosa;Listino;Sconto;Incassato;Rimborsato;Valuta;Metodo;Stato;Nota sconto");
        foreach (var p in righe)
        {
            var cosa = p.Tipo switch
            {
                TipoPagamento.Consulenza => $"Consulenza {GECO.Corso.Web.Billing.OrdineCalcolo.Ore(p.Ore ?? 0)}",
                TipoPagamento.Misto => $"Piano {p.Piano} + consulenza {GECO.Corso.Web.Billing.OrdineCalcolo.Ore(p.Ore ?? 0)}",
                TipoPagamento.Rate => $"Piano {p.Piano}, rata {p.RataNumero}/{p.RateTotali}",
                TipoPagamento.Saldo => $"Piano {p.Piano}, saldo del residuo",
                _ => $"Piano {p.Piano}",
            };
            sb.AppendLine(string.Join(';', new[]
            {
                p.Id.ToString("N")[..8].ToUpperInvariant(), p.PagatoIl?.ToString("yyyy-MM-dd HH:mm") ?? "", p.CreatoIl.ToString("yyyy-MM-dd HH:mm"),
                Q(p.Email), Q(p.Intestatario), Q(p.PartitaIva), p.Paese ?? "", p.Tipo.ToString(), cosa,
                p.ImportoListinoCentesimi > 0 ? E(p.ImportoListinoCentesimi) : "", E(p.ScontoCentesimi), E(p.ImportoCentesimi), E(p.ImportoRimborsatoCentesimi),
                p.Valuta.ToUpperInvariant(), p.Metodo ?? "", p.Stato.ToString(), Q(p.NotaSconto),
            }));
        }
        return sb.ToString();
    });

    public Task<List<AbbonamentoRiga>> ListaAbbonamentiAsync() => InScopeAsync(async (sp, db) =>
        (await db.Abbonamenti.AsNoTracking().OrderByDescending(a => a.CreatoIl).Take(100).ToListAsync())
            .Select(a => new AbbonamentoRiga(a.Id, a.Email, a.Piano, a.RatePagate, a.RateTotali, a.RataCentesimi, a.Valuta, a.Stato, a.UltimoPagamentoIl, a.DaRivedere, a.Nota, a.StripeSubscriptionId)).ToList());

    /// <summary>
    /// Il cliente ha saldato il residuo fuori da Stripe (bonifico): l'abbonamento si annulla su Stripe, risulta completato, tutto il corso si apre
    /// e si registra un pagamento di saldo. Se l'accesso era sospeso per una rata non pagata, si riattiva.
    /// </summary>
    public Task<(bool Ok, string Messaggio)> SegnaSaldatoAsync(Guid abbonamentoId) => InScopeAsync(async (sp, db) =>
    {
        var ab = await db.Abbonamenti.FirstOrDefaultAsync(a => a.Id == abbonamentoId);
        if (ab is null || ab.Stato != StatoAbbonamento.InCorso) return (false, "Questo abbonamento non è più in corso.");
        var residue = Math.Max(ab.RateTotali - ab.RatePagate, 0);
        var importo = ab.RataCentesimi * residue;
        try { await sp.GetRequiredService<GECO.Corso.Web.Billing.IStripeAbbonamenti>().AnnullaAsync(ab.StripeSubscriptionId); }
        catch (Exception ex) { return (false, "Stripe non ha annullato l'abbonamento, non cambio nulla: " + ex.Message); }

        var adesso = time.GetUtcNow().UtcDateTime;
        ab.RatePagate = ab.RateTotali;
        ab.Stato = StatoAbbonamento.Completato;
        ab.UltimoPagamentoIl = adesso;
        ab.DaRivedere = false;
        ab.Nota = $"Saldato fuori da Stripe il {adesso:dd/MM/yyyy} ({residue} rate residue, {GECO.Corso.Web.Billing.OrdineCalcolo.Euro(importo, ab.Valuta)})";
        var p = Pagamento.Create("manuale-" + Guid.NewGuid().ToString("N"), ab.Email, ab.Piano, StatoPagamento.Pagato, adesso);
        p.Tipo = TipoPagamento.Saldo;
        p.ImportoCentesimi = importo;
        p.ImportoListinoCentesimi = importo;
        p.Valuta = ab.Valuta;
        p.PagatoIl = adesso;
        p.StudenteId = ab.StudenteId;
        p.RateTotali = ab.RateTotali;
        p.Metodo = "bonifico";
        db.Pagamenti.Add(p);
        db.Eventi.Add(Evento.Create(TipoEvento.PagamentoRicevuto, adesso, ab.StudenteId, dettaglio: "saldo piano (bonifico)"));
        if (ab.SospesoPerRata && ab.StudenteId is { } id)
        {
            var users = sp.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Studente>>();
            if (await users.FindByIdAsync(id.ToString()) is { } st && st.Stato == StatoStudente.Sospeso)
            {
                st.Stato = StatoStudente.Attivo;
                await users.UpdateAsync(st);
                await users.UpdateSecurityStampAsync(st);
                db.Eventi.Add(Evento.Create(TipoEvento.Riattivato, adesso, st.Id, dettaglio: "saldo manuale"));
            }
        }
        ab.SospesoPerRata = false;
        await db.SaveChangesAsync();
        LessonAccessService.Invalida();
        return (true, $"Segnato come saldato: {residue} rate, {GECO.Corso.Web.Billing.OrdineCalcolo.Euro(importo, ab.Valuta)}. L'abbonamento su Stripe è annullato e tutto il corso è aperto.");
    });

    /// <summary>Prezzi dei piani da Stripe (per l'anteprima dei link). Null se i pagamenti sono spenti.</summary>
    public Task<GECO.Corso.Web.Billing.Listino?> ListinoAsync() => InScopeAsync(async (sp, db) => await sp.GetRequiredService<IBillingService>().GetListinoAsync());

    public bool PagamentiAbilitati { get { using var scope = scopes.CreateScope(); return scope.ServiceProvider.GetRequiredService<IBillingService>().IsEnabled; } }

    /// <summary>Crea il link di pagamento da mandare allo studente dopo la call (scade dopo 24 ore).</summary>
    public Task<(CheckoutLink? Link, string? Errore)> CreaLinkPagamentoAsync(string email, Piano piano) => InScopeAsync(async (sp, db) =>
    {
        email = (email ?? "").Trim();
        if (!email.Contains('@') || email.Length < 5) return ((CheckoutLink?)null, (string?)"Inserisci un'email valida.");
        var billing = sp.GetRequiredService<IBillingService>();
        if (!billing.IsEnabled) return (null, "I pagamenti non sono abilitati: mancano le chiavi Stripe sul server.");

        var studenteId = await db.Users.AsNoTracking().Where(u => u.Email == email).Select(u => (Guid?)u.Id).FirstOrDefaultAsync();
        try
        {
            var link = await billing.CreateCheckoutLinkAsync(email, piano, "admin", studenteId);
            db.Eventi.Add(Evento.Create(TipoEvento.LinkPagamentoCreato, Adesso, studenteId, dettaglio: piano.ToString()));
            await db.SaveChangesAsync();
            return (link, null);
        }
        catch (Stripe.StripeException ex)
        {
            return (null, "Stripe ha rifiutato la richiesta: " + (ex.StripeError?.Message ?? ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return (null, ex.Message);
        }
    });

    public Task SegnaPagamentoRivistoAsync(Guid id) => InScopeAsync(async (sp, db) =>
    {
        var p = await db.Pagamenti.FirstOrDefaultAsync(x => x.Id == id);
        if (p is null) return 0;
        p.DaRivedere = false;
        await db.SaveChangesAsync();
        return 0;
    });

    // ---------- pagamenti non riusciti ----------

    /// <summary>Gli ultimi 300 pagamenti non riusciti (abbandoni, rifiuti, rate), dal più recente.</summary>
    public Task<List<TentativoRiga>> ListaTentativiAsync() => InScopeAsync(async (sp, db) =>
    {
        var righe = await db.TentativiPagamento.AsNoTracking().OrderByDescending(t => t.AvvenutoIl).Take(300).ToListAsync();
        return righe.Select(t => new TentativoRiga(t.Id, t.Tipo, t.Email, t.Piano, t.ImportoCentesimi, t.Valuta, t.Metodo, t.Motivo, t.AvvenutoIl, t.RisoltoIl, t.Gestito)).ToList();
    });

    public Task SegnaTentativoGestitoAsync(Guid id) => InScopeAsync(async (sp, db) =>
    {
        var t = await db.TentativiPagamento.FirstOrDefaultAsync(x => x.Id == id);
        if (t is null) return 0;
        t.Gestito = true;
        await db.SaveChangesAsync();
        return 0;
    });

    // ---------- import ----------

    public Task<List<ImportRiga>> ScansionaAsync() => InScopeAsync((sp, db) => sp.GetRequiredService<ImportService>().ScanAsync());

    public Task<List<ImportRiga>> ApplicaImportAsync(IEnumerable<string> numeri) => InScopeAsync(async (sp, db) =>
    {
        var r = await sp.GetRequiredService<ImportService>().ApplyAsync(numeri);
        LessonAccessService.Invalida();
        return r;
    });
}
