using GECO.Corso.Domain;
using GECO.Corso.Domain.Enums;
using GECO.Corso.Web.Billing;

namespace GECO.Corso.IntegrationTests.Billing;

/// <summary>Piano Starter e passaggio di piano di chi paga a rate (le rate già versate si scalano).</summary>
public class StarterECreditoTests
{
    private static Listino L() => new(new Dictionary<Piano, PrezzoPiano>
    {
        [Piano.Starter] = new(29700, "eur"), [Piano.Base] = new(99900, "eur"), [Piano.Avanzato] = new(149900, "eur"), [Piano.Pro] = new(199900, "eur"),
    });

    [Fact]
    public void Lo_starter_vede_solo_le_sue_lezioni()
    {
        Assert.Equal(StatoAccesso.Accessibile, AccessPolicy.Valuta(StatoStudente.Attivo, Piano.Starter, true, Piano.Starter));
        Assert.Equal(StatoAccesso.Bloccata, AccessPolicy.Valuta(StatoStudente.Attivo, Piano.Starter, true, Piano.Base));
        Assert.Equal(StatoAccesso.Accessibile, AccessPolicy.Valuta(StatoStudente.Attivo, Piano.Base, true, Piano.Starter));
    }

    [Fact]
    public void Da_starter_a_base_si_paga_la_differenza()
        => Assert.Equal(70200, L().Differenza(Piano.Starter, Piano.Base)!.Centesimi);

    [Fact]
    public void Chi_ha_pagato_tre_rate_da_49_passando_all_avanzato_paga_il_prezzo_meno_147()
        => Assert.Equal(149900 - 3 * 4900, L().ConCredito(Piano.Base, AccessPolicy.PagatoFinora(0, 4900, 3)).Differenza(Piano.Base, Piano.Avanzato)!.Centesimi);

    [Fact]
    public void Il_credito_non_cambia_il_listino_originale()
    {
        var l = L();
        _ = l.ConCredito(Piano.Base, 14700);
        Assert.Equal(99900, l.Prezzo(Piano.Base)!.Centesimi);
    }

    [Fact]
    public void Con_il_credito_di_un_piano_base_pagato_quasi_per_intero_la_differenza_resta_positiva()
        => Assert.Equal(149900 - 4900 * 11, L().ConCredito(Piano.Base, 4900 * 11).Differenza(Piano.Base, Piano.Avanzato)!.Centesimi);

    [Theory]
    [InlineData("starter", Piano.Starter)]
    [InlineData("base", Piano.Base)]
    public void Lo_slug_del_piano_si_legge(string slug, Piano atteso)
    {
        Assert.True(PianoSlug.TryParse(slug, out var p));
        Assert.Equal(atteso, p);
    }

    [Theory]
    // 12 rate da 49 su 7 moduli: i moduli si aprono per interi, legati alle rate pagate
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(6, 4)]
    [InlineData(11, 7)]
    [InlineData(12, 7)]
    public void La_membership_apre_moduli_interi_in_base_alle_rate(int pagate, int attesi)
        => Assert.Equal(attesi, AccessPolicy.UnitaSbloccate(7, 0, 4900, pagate, 12));
}
