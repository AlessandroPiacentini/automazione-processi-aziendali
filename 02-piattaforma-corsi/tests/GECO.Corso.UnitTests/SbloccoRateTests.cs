using GECO.Corso.Domain;
using GECO.Corso.Domain.Enums;

namespace GECO.Corso.UnitTests;

/// <summary>Pagamento a rate con sblocco progressivo: quante lezioni si aprono in base a quanto è stato pagato.</summary>
public class SbloccoRateTests
{
    [Theory]
    // totale lezioni, anticipo, rata, rate pagate, rate totali -> lezioni aperte
    [InlineData(29, 0, 10000, 1, 12, 3)]          // 1/12 di 29 = 2,4 -> 3: già con la prima rata se ne apre qualcuna
    [InlineData(29, 0, 10000, 6, 12, 15)]         // metà: 14,5 -> 15
    [InlineData(29, 0, 10000, 11, 12, 27)]        // 11/12 di 29 = 26,6 -> 27
    [InlineData(29, 0, 10000, 12, 12, 29)]        // tutte le rate: tutto
    [InlineData(10, 20000, 10000, 1, 4, 5)]       // anticipo 200 + rata 100 su 600: metà delle lezioni
    [InlineData(10, 20000, 10000, 2, 4, 7)]       // 400/600 = 66,7% -> 7
    [InlineData(10, 20000, 10000, 4, 4, 10)]
    [InlineData(10, 90000, 10000, 1, 4, 10)]      // anticipo grande: 1000/1300 -> quasi tutto (8, ma ceil dà 8)
    public void Le_lezioni_aperte_seguono_la_quota_pagata(int totale, long anticipo, long rata, int pagate, int rate, int attese)
    {
        var aperte = AccessPolicy.UnitaSbloccate(totale, anticipo, rata, pagate, rate);
        if (anticipo == 90000) Assert.Equal(8, aperte);              // 1000 / 1300 di 10 = 7,69 -> 8
        else Assert.Equal(attese, aperte);
    }

    [Fact]
    public void Con_la_prima_rata_si_apre_sempre_almeno_una_lezione()
        => Assert.True(AccessPolicy.UnitaSbloccate(3, 0, 100, 1, 24) >= 1);

    [Fact]
    public void Mai_piu_delle_lezioni_che_ci_sono()
    {
        Assert.Equal(5, AccessPolicy.UnitaSbloccate(5, 0, 100, 99, 12));
        Assert.Equal(0, AccessPolicy.UnitaSbloccate(0, 0, 100, 1, 12));
    }

    [Fact]
    public void Con_dati_incoerenti_non_si_nega_l_accesso_per_un_errore_di_calcolo()
        => Assert.Equal(7, AccessPolicy.UnitaSbloccate(7, 0, 0, 1, 12));    // importo rata zero: niente limite

    [Fact]
    public void Una_lezione_accessibile_oltre_il_limite_resta_in_attesa_ma_le_altre_regole_non_cambiano()
    {
        Assert.Equal(StatoAccesso.InAttesaRate, AccessPolicy.Valuta(StatoStudente.Attivo, Piano.Pro, true, Piano.Base, oltreLimiteRate: true));
        Assert.Equal(StatoAccesso.Accessibile, AccessPolicy.Valuta(StatoStudente.Attivo, Piano.Pro, true, Piano.Base, oltreLimiteRate: false));
        // il limite non rende accessibile ciò che non lo è
        Assert.Equal(StatoAccesso.Bloccata, AccessPolicy.Valuta(StatoStudente.Attivo, Piano.Base, true, Piano.Pro, oltreLimiteRate: true));
        Assert.Equal(StatoAccesso.NonDisponibile, AccessPolicy.Valuta(StatoStudente.Sospeso, Piano.Pro, true, Piano.Base, oltreLimiteRate: true));
        Assert.Equal(StatoAccesso.NonDisponibile, AccessPolicy.Valuta(StatoStudente.Attivo, Piano.Pro, false, Piano.Base, oltreLimiteRate: true));
    }
}
