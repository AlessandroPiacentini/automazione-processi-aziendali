using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure.Mailing;
using GECO.Corso.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Infrastructure.Services;

public class InvitoTokenProviderOptions : DataProtectionTokenProviderOptions
{
    public InvitoTokenProviderOptions() { Name = "Invito"; TokenLifespan = TimeSpan.FromDays(7); }
}

/// <summary>Provider dedicato: l'invito vale 7 giorni, il reset resta sul provider di default (2 ore).</summary>
public class InvitoTokenProvider(
    IDataProtectionProvider dp,
    IOptions<InvitoTokenProviderOptions> options,
    Microsoft.Extensions.Logging.ILogger<DataProtectorTokenProvider<Studente>> logger)
    : DataProtectorTokenProvider<Studente>(dp, options, logger);

public record InviteResult(Studente Studente, string Link, bool EmailInviata, string? Errore);

public class InviteService(
    UserManager<Studente> users,
    CorsoDbContext db,
    IMailSender mail,
    IOptions<CorsoOptions> corso,
    TimeProvider time)
{
    public const string ProviderInvito = "Invito";
    private const string Purpose = "Invito";

    public async Task<(InviteResult? Risultato, IdentityResult Esito)> CreateStudentAsync(
        string email, string nome, Piano piano, IReadOnlyCollection<Guid>? soloModuli = null, CancellationToken ct = default)
    {
        var s = Studente.Create(email, nome, piano, time.GetUtcNow().UtcDateTime);
        if (soloModuli is not null) s.LimitaAiModuli(soloModuli);   // salvati insieme allo studente, in un'unica scrittura
        var esito = await users.CreateAsync(s); // nessuna password: la sceglie lo studente
        if (!esito.Succeeded) return (null, esito);
        return (await SendInviteAsync(s, ct), esito);
    }

    /// <summary>Invia (o reinvia) l'invito. Il cambio di security stamp invalida i link precedenti.</summary>
    public async Task<InviteResult?> ResendAsync(Guid studenteId, CancellationToken ct = default)
    {
        var s = await users.FindByIdAsync(studenteId.ToString());
        if (s is null || s.InvitoAccettatoIl is not null) return null;
        await users.UpdateSecurityStampAsync(s);
        return await SendInviteAsync(s, ct);
    }

    public async Task<string> BuildInviteLinkAsync(Studente s)
    {
        var token = await users.GenerateUserTokenAsync(s, ProviderInvito, Purpose);
        return $"{Base()}/invito?u={s.Id}&t={Uri.EscapeDataString(token)}";
    }

    private async Task<InviteResult> SendInviteAsync(Studente s, CancellationToken ct)
    {
        var link = await BuildInviteLinkAsync(s);
        string? errore = null;
        var inviata = false;
        try
        {
            await mail.SendAsync(EmailTemplates.Invito(s.Email!, s.Nome, link), ct);
            inviata = mail.Configured;
        }
        catch (Exception ex)
        {
            errore = ex.Message;
        }
        db.Eventi.Add(Evento.Create(TipoEvento.InvitoInviato, time.GetUtcNow().UtcDateTime, s.Id,
            dettaglio: inviata ? "email inviata" : "email non inviata"));
        await db.SaveChangesAsync(ct);
        return new InviteResult(s, link, inviata, errore);
    }

    public async Task<bool> IsInviteTokenValidAsync(Guid studenteId, string token)
    {
        var s = await users.FindByIdAsync(studenteId.ToString());
        return s is not null && s.InvitoAccettatoIl is null
            && await users.VerifyUserTokenAsync(s, ProviderInvito, Purpose, token);
    }

    public async Task<(Studente? Studente, IdentityResult Esito)> AcceptAsync(Guid studenteId, string token, string password, CancellationToken ct = default)
    {
        var s = await users.FindByIdAsync(studenteId.ToString());
        if (s is null || s.InvitoAccettatoIl is not null
            || !await users.VerifyUserTokenAsync(s, ProviderInvito, Purpose, token))
            return (null, IdentityResult.Failed(new IdentityError { Code = "InvitoNonValido", Description = "Il link non è valido o è scaduto." }));

        var esito = await users.AddPasswordAsync(s, password);
        if (!esito.Succeeded) return (null, esito);

        s.EmailConfirmed = true;
        s.InvitoAccettatoIl = time.GetUtcNow().UtcDateTime;
        await users.UpdateAsync(s);
        await users.UpdateSecurityStampAsync(s); // il link diventa monouso

        db.Eventi.Add(Evento.Create(TipoEvento.PasswordImpostata, s.InvitoAccettatoIl.Value, s.Id));
        await db.SaveChangesAsync(ct);

        try { await mail.SendAsync(EmailTemplates.Benvenuto(s.Email!, s.Nome, Base() + "/"), ct); }
        catch { /* il benvenuto non è critico */ }
        return (s, esito);
    }

    /// <summary>Risposta sempre identica per chi chiama: non rivela se l'email esiste.</summary>
    public async Task RequestResetAsync(string email, CancellationToken ct = default)
    {
        var s = await users.FindByEmailAsync(email.Trim());
        if (s is null || s.Stato != StatoStudente.Attivo || !s.EmailConfirmed) return;

        var token = await users.GeneratePasswordResetTokenAsync(s);
        var link = $"{Base()}/reimposta-password?u={s.Id}&t={Uri.EscapeDataString(token)}";
        db.Eventi.Add(Evento.Create(TipoEvento.ResetRichiesto, time.GetUtcNow().UtcDateTime, s.Id));
        await db.SaveChangesAsync(ct);
        try { await mail.SendAsync(EmailTemplates.ResetPassword(s.Email!, s.Nome, link), ct); }
        catch { /* stessa risposta in ogni caso */ }
    }

    public async Task<IdentityResult> ResetPasswordAsync(Guid studenteId, string token, string password)
    {
        var s = await users.FindByIdAsync(studenteId.ToString());
        if (s is null || s.Stato != StatoStudente.Attivo)
            return IdentityResult.Failed(new IdentityError { Code = "ResetNonValido", Description = "Il link non è valido o è scaduto." });
        var esito = await users.ResetPasswordAsync(s, token, password);
        if (esito.Succeeded)
        {
            db.Eventi.Add(Evento.Create(TipoEvento.PasswordImpostata, time.GetUtcNow().UtcDateTime, s.Id, dettaglio: "reset"));
            await db.SaveChangesAsync();
        }
        return esito;
    }

    private string Base() => corso.Value.BaseUrl.TrimEnd('/');
}

public static class InviteServiceCollectionExtensions
{
    public static IServiceCollection AddCorsoServices(this IServiceCollection services)
    {
        services.AddScoped<InviteService>();
        services.AddScoped<ProgressService>();
        services.AddSingleton<TelemetriaService>();
        services.AddSingleton<AnalisiRegistro>();
        services.AddSingleton<AnalisiService>();
        services.AddSingleton<GECO.Corso.Infrastructure.Seeding.AllineamentoCatalogo>();
        return services;
    }
}
