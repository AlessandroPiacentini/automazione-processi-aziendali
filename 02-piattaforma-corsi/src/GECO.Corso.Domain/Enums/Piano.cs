namespace GECO.Corso.Domain.Enums;

/// <summary>Piano acquistato. Il valore numerico è il rango: più alto = più contenuti.</summary>
public enum Piano
{
    /// <summary>Ingresso: moduli 1 e 2 e la registrazione del webinar. Prezzo fisso in configurazione (Starter:*), pagamento singolo.</summary>
    Starter = 0,
    Base = 1,
    Avanzato = 2,
    Pro = 3,
}

public enum StatoStudente
{
    Attivo = 1,
    Sospeso = 2,
}

public enum TipoEvento
{
    Login = 1,
    LoginFallito = 2,
    Logout = 3,
    InvitoInviato = 4,
    PasswordImpostata = 5,
    ResetRichiesto = 6,
    VideoAperto = 7,
    Download = 8,
    LezioneCompletata = 9,
    PianoCambiato = 10,
    Sospeso = 11,
    Riattivato = 12,
    ImportApplicato = 13,
    PagamentoRicevuto = 14,
    PagamentoRimborsato = 15,
    PagamentoContestato = 16,
    LinkPagamentoCreato = 17,
    PaginaVista = 18,
    UpsellVisto = 19,
    UpsellClic = 20,
    TestSvolto = 21,
    AttestatoEmesso = 22,
}
