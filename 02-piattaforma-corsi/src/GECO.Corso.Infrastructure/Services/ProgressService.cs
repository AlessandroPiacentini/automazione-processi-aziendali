using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GECO.Corso.Infrastructure.Services;

public static class ProgressRules
{
    public const double SogliaCompletamento = 0.90;

    /// <summary>Posizione massima raggiunta, limitata alla durata nota al server.</summary>
    public static int SecondiVisti(int precedente, int posizione, int? durata)
    {
        var p = Math.Max(0, posizione);
        if (durata is > 0) p = Math.Min(p, durata.Value);
        return Math.Max(precedente, p);
    }

    public static bool Completata(int secondiVisti, int? durata)
        => durata is > 0 && secondiVisti >= durata.Value * SogliaCompletamento;
}

public class ProgressService(CorsoDbContext db, TimeProvider time)
{
    /// <summary>Registra la posizione. La durata è quella del server, mai quella del client.</summary>
    public async Task<Avanzamento> RecordAsync(Guid studenteId, Lezione lezione, int posizione, CancellationToken ct = default)
    {
        var adesso = time.GetUtcNow().UtcDateTime;
        var av = await db.Avanzamenti.FindAsync([studenteId, lezione.Id], ct);
        if (av is null)
        {
            av = Avanzamento.Create(studenteId, lezione.Id, adesso);
            db.Avanzamenti.Add(av);
        }

        av.SecondiVisti = ProgressRules.SecondiVisti(av.SecondiVisti, posizione, lezione.DurataSecondi);
        av.UltimaPosizione = Math.Clamp(posizione, 0, lezione.DurataSecondi ?? int.MaxValue);
        av.AggiornatoIl = adesso;

        if (av.CompletataIl is null && ProgressRules.Completata(av.SecondiVisti, lezione.DurataSecondi))
            await CompletaAsync(av, studenteId, lezione.Id, adesso, ct);

        await TocaUltimoAccessoAsync(studenteId, adesso, ct);
        await db.SaveChangesAsync(ct);
        return av;
    }

    public async Task MarkCompleteAsync(Guid studenteId, Lezione lezione, CancellationToken ct = default)
    {
        var adesso = time.GetUtcNow().UtcDateTime;
        var av = await db.Avanzamenti.FindAsync([studenteId, lezione.Id], ct);
        if (av is null)
        {
            av = Avanzamento.Create(studenteId, lezione.Id, adesso);
            db.Avanzamenti.Add(av);
        }
        av.AggiornatoIl = adesso;
        if (av.CompletataIl is null) await CompletaAsync(av, studenteId, lezione.Id, adesso, ct);
        await db.SaveChangesAsync(ct);
    }

    private Task CompletaAsync(Avanzamento av, Guid studenteId, Guid lezioneId, DateTime adesso, CancellationToken ct)
    {
        av.CompletataIl = adesso;
        db.Eventi.Add(Evento.Create(TipoEvento.LezioneCompletata, adesso, studenteId, lezioneId));
        return Task.CompletedTask;
    }

    private async Task TocaUltimoAccessoAsync(Guid studenteId, DateTime adesso, CancellationToken ct)
    {
        var s = await db.Users.FirstOrDefaultAsync(u => u.Id == studenteId, ct);
        if (s is not null && (s.UltimoAccesso is null || adesso - s.UltimoAccesso > TimeSpan.FromHours(1)))
            s.UltimoAccesso = adesso;
    }
}
