using GECO.Corso.Domain.Enums;
using Microsoft.AspNetCore.Identity;

namespace GECO.Corso.Domain.Entities;

public class Studente : IdentityUser<Guid>
{
    public string Nome { get; set; } = "";
    public Piano Piano { get; set; } = Piano.Base;
    public StatoStudente Stato { get; set; } = StatoStudente.Attivo;
    public DateTime CreatoIl { get; set; }
    public DateTime? UltimoAccesso { get; set; }
    public DateTime? InvitoAccettatoIl { get; set; }
    public string? NoteAdmin { get; set; }
    /// <summary>Account interno (admin, prova): le statistiche lo escludono di default.</summary>
    public bool Interno { get; set; }
    /// <summary>Accesso senza piano: vede solo i moduli scelti dall'admin (<see cref="Moduli"/>). Senza moduli non vede nulla.</summary>
    public bool SoloModuli { get; set; }
    /// <summary>Moduli aperti per intero a questo studente, qualunque sia il piano minimo delle lezioni.</summary>
    public List<AccessoModulo> Moduli { get; set; } = [];

    public static Studente Create(string email, string nome, Piano piano, DateTime adesso)
    {
        email = email.Trim();
        return new Studente
        {
            Id = Guid.NewGuid(),
            Email = email,
            UserName = email,
            Nome = nome.Trim(),
            Piano = piano,
            Stato = StatoStudente.Attivo,
            CreatoIl = adesso,
        };
    }

    /// <summary>Passa all'accesso per moduli scelti. Il piano torna al più basso: non vale più nulla finché resta così.</summary>
    public void LimitaAiModuli(IEnumerable<Guid> moduli)
    {
        SoloModuli = true;
        Piano = Piano.Starter;
        Moduli = moduli.Distinct().Select(m => new AccessoModulo { StudenteId = Id, ModuloId = m }).ToList();
    }
}

public class AccessoModulo
{
    public Guid StudenteId { get; set; }
    public Guid ModuloId { get; set; }
}
