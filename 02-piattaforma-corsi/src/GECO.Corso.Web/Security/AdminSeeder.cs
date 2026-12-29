using GECO.Corso.Domain.Entities;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Infrastructure;
using GECO.Corso.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace GECO.Corso.Web.Security;

public static class AdminSeeder
{
    public const string RuoloAdmin = "Admin";

    /// <summary>
    /// Crea il ruolo Admin e, se ADMIN_EMAIL è impostata e l'utente non esiste, lo crea (piano Pro) e gli manda l'invito.
    /// Senza SMTP il link va SOLO su stdout (si legge con `docker logs`), mai nei file di log.
    /// </summary>
    public static async Task SeedAsync(IServiceProvider sp, CancellationToken ct = default)
    {
        await using var scope = sp.CreateAsyncScope();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<Studente>>();
        var invite = scope.ServiceProvider.GetRequiredService<InviteService>();
        var email = scope.ServiceProvider.GetRequiredService<IOptions<CorsoOptions>>().Value.AdminEmail;

        if (!await roles.RoleExistsAsync(RuoloAdmin))
            await roles.CreateAsync(new IdentityRole<Guid>(RuoloAdmin) { Id = Guid.NewGuid() });

        if (string.IsNullOrWhiteSpace(email)) return;

        var admin = await users.FindByEmailAsync(email.Trim());
        if (admin is null)
        {
            var (risultato, esito) = await invite.CreateStudentAsync(email, "Amministratore", Piano.Pro, ct: ct);
            if (risultato is null) { Console.Error.WriteLine("ADMIN_EMAIL: impossibile creare l'utente: " + string.Join("; ", esito.Errors.Select(e => e.Description))); return; }
            admin = risultato.Studente;
            if (!risultato.EmailInviata)
                Console.WriteLine($"[GECO.Corso] Invito amministratore ({email}): {risultato.Link}");
        }

        if (!await users.IsInRoleAsync(admin, RuoloAdmin))
            await users.AddToRoleAsync(admin, RuoloAdmin);
    }
}
