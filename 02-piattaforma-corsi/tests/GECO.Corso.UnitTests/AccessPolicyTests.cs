using GECO.Corso.Domain;
using GECO.Corso.Domain.Enums;

namespace GECO.Corso.UnitTests;

/// <summary>Tabella letterale: i risultati attesi sono scritti a mano, non calcolati con la regola.</summary>
public class AccessPolicyTests
{
    // stato, piano studente, pubblicata, piano minimo, atteso
    public static TheoryData<StatoStudente, Piano, bool, Piano, bool> Casi => new()
    {
        // Attivo + pubblicata
        { StatoStudente.Attivo, Piano.Base, true, Piano.Base, true },
        { StatoStudente.Attivo, Piano.Base, true, Piano.Avanzato, false },
        { StatoStudente.Attivo, Piano.Base, true, Piano.Pro, false },
        { StatoStudente.Attivo, Piano.Avanzato, true, Piano.Base, true },
        { StatoStudente.Attivo, Piano.Avanzato, true, Piano.Avanzato, true },
        { StatoStudente.Attivo, Piano.Avanzato, true, Piano.Pro, false },
        { StatoStudente.Attivo, Piano.Pro, true, Piano.Base, true },
        { StatoStudente.Attivo, Piano.Pro, true, Piano.Avanzato, true },
        { StatoStudente.Attivo, Piano.Pro, true, Piano.Pro, true },
        // Attivo + non pubblicata: mai
        { StatoStudente.Attivo, Piano.Base, false, Piano.Base, false },
        { StatoStudente.Attivo, Piano.Base, false, Piano.Avanzato, false },
        { StatoStudente.Attivo, Piano.Base, false, Piano.Pro, false },
        { StatoStudente.Attivo, Piano.Avanzato, false, Piano.Base, false },
        { StatoStudente.Attivo, Piano.Avanzato, false, Piano.Avanzato, false },
        { StatoStudente.Attivo, Piano.Avanzato, false, Piano.Pro, false },
        { StatoStudente.Attivo, Piano.Pro, false, Piano.Base, false },
        { StatoStudente.Attivo, Piano.Pro, false, Piano.Avanzato, false },
        { StatoStudente.Attivo, Piano.Pro, false, Piano.Pro, false },
        // Sospeso: mai
        { StatoStudente.Sospeso, Piano.Base, true, Piano.Base, false },
        { StatoStudente.Sospeso, Piano.Base, true, Piano.Avanzato, false },
        { StatoStudente.Sospeso, Piano.Base, true, Piano.Pro, false },
        { StatoStudente.Sospeso, Piano.Avanzato, true, Piano.Base, false },
        { StatoStudente.Sospeso, Piano.Avanzato, true, Piano.Avanzato, false },
        { StatoStudente.Sospeso, Piano.Avanzato, true, Piano.Pro, false },
        { StatoStudente.Sospeso, Piano.Pro, true, Piano.Base, false },
        { StatoStudente.Sospeso, Piano.Pro, true, Piano.Avanzato, false },
        { StatoStudente.Sospeso, Piano.Pro, true, Piano.Pro, false },
        { StatoStudente.Sospeso, Piano.Base, false, Piano.Base, false },
        { StatoStudente.Sospeso, Piano.Base, false, Piano.Avanzato, false },
        { StatoStudente.Sospeso, Piano.Base, false, Piano.Pro, false },
        { StatoStudente.Sospeso, Piano.Avanzato, false, Piano.Base, false },
        { StatoStudente.Sospeso, Piano.Avanzato, false, Piano.Avanzato, false },
        { StatoStudente.Sospeso, Piano.Avanzato, false, Piano.Pro, false },
        { StatoStudente.Sospeso, Piano.Pro, false, Piano.Base, false },
        { StatoStudente.Sospeso, Piano.Pro, false, Piano.Avanzato, false },
        { StatoStudente.Sospeso, Piano.Pro, false, Piano.Pro, false },
    };

    [Theory]
    [MemberData(nameof(Casi))]
    public void PuoVedere_segue_la_tabella(StatoStudente stato, Piano piano, bool pubblicata, Piano minimo, bool atteso)
        => Assert.Equal(atteso, AccessPolicy.PuoVedere(stato, piano, pubblicata, minimo));

    [Theory]
    [MemberData(nameof(Casi))]
    public void Valuta_e_coerente_con_PuoVedere(StatoStudente stato, Piano piano, bool pubblicata, Piano minimo, bool atteso)
    {
        var r = AccessPolicy.Valuta(stato, piano, pubblicata, minimo);
        Assert.Equal(atteso, r == StatoAccesso.Accessibile);
    }

    [Fact]
    public void Lezione_di_piano_superiore_pubblicata_e_bloccata_non_nascosta()
        => Assert.Equal(StatoAccesso.Bloccata, AccessPolicy.Valuta(StatoStudente.Attivo, Piano.Base, true, Piano.Avanzato));

    [Fact]
    public void Non_pubblicata_o_sospeso_e_non_disponibile()
    {
        Assert.Equal(StatoAccesso.NonDisponibile, AccessPolicy.Valuta(StatoStudente.Attivo, Piano.Pro, false, Piano.Base));
        Assert.Equal(StatoAccesso.NonDisponibile, AccessPolicy.Valuta(StatoStudente.Sospeso, Piano.Pro, true, Piano.Base));
    }
}
