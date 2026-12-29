using GECO.Corso.Domain;
using GECO.Corso.Domain.Enums;

namespace GECO.Corso.UnitTests;

public class AccessoModuliPolicyTests
{
    [Theory]
    // stato, pubblicata, modulo concesso, solo moduli, atteso (piano Base, lezione Avanzato)
    [InlineData(StatoStudente.Attivo, true, true, true, StatoAccesso.Accessibile)]
    [InlineData(StatoStudente.Attivo, true, true, false, StatoAccesso.Accessibile)]
    [InlineData(StatoStudente.Attivo, true, false, true, StatoAccesso.NonDisponibile)]
    [InlineData(StatoStudente.Attivo, true, false, false, StatoAccesso.Bloccata)]
    [InlineData(StatoStudente.Sospeso, true, true, true, StatoAccesso.NonDisponibile)]
    [InlineData(StatoStudente.Attivo, false, true, true, StatoAccesso.NonDisponibile)]
    public void Moduli_concessi(StatoStudente stato, bool pubblicata, bool concesso, bool soloModuli, StatoAccesso atteso)
        => Assert.Equal(atteso, AccessPolicy.Valuta(stato, Piano.Base, pubblicata, Piano.Avanzato, false, concesso, soloModuli));
}
