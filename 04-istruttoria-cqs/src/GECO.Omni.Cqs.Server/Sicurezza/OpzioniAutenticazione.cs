namespace GECO.Omni.Cqs.Server.Sicurezza;

/// <summary>Vocabolario chiuso dei ruoli (docs/architettura/api-integrazione.md §4) — stringa grezza sui claim, mai un enum (un deployment può avere un ruolo nuovo prima che il codice lo conosca — coerente coi vocabolari <c>*Valori</c> di Istruttoria).</summary>
public static class RuoloValori
{
    public const string Istruttore = "istruttore";
    public const string Approvatore = "approvatore";
    public const string Revisore = "revisore";
    public const string AmministratoreDefinizioni = "amministratore-definizioni";
    public const string Amministratore = "amministratore";

    /// <summary>Ruolo delle chiavi API (§4: "sistema" — crea pratiche, carica documenti/dati di sistema, avvia istruttorie, legge esiti; mai decide).</summary>
    public const string Sistema = "sistema";

    public static readonly IReadOnlyList<string> Tutti = [Istruttore, Approvatore, Revisore, AmministratoreDefinizioni, Amministratore, Sistema];
}

/// <summary>Configurazione dell'autenticazione POC (ADR-09, sezione <c>GECOOmniServer:Autenticazione</c>) — utenti nominativi con password con hash, chiavi API per i sistemi.</summary>
public sealed class OpzioniAutenticazione
{
    /// <summary>Chiave simmetrica di firma dei JWT emessi al login — mai in appsettings.json tracciato, solo user-secrets o variabile d'ambiente (stessa regola di <c>AdminApiKey</c> nella demo).</summary>
    public string ChiaveFirmaJwt { get; init; } = "";

    public string Issuer { get; init; } = "geco-omni-cqs-server";
    public string Audience { get; init; } = "geco-omni-cqs-api";
    public int DurataTokenMinuti { get; init; } = 60;

    public IReadOnlyList<UtentePocoOptions> Utenti { get; init; } = [];
    public IReadOnlyList<ChiaveApiOptions> ChiaviApi { get; init; } = [];
}

/// <summary>Un utente nominativo POC. <see cref="HashPassword"/> è prodotto da <see cref="PasswordHasherPoc.CalcolaHash"/>, mai la password in chiaro.</summary>
public sealed class UtentePocoOptions
{
    public required string NomeUtente { get; init; }
    public required string HashPassword { get; init; }
    public required string Ruolo { get; init; }
    public required string TenantId { get; init; }
    public string? NomeVisualizzato { get; init; }
}

/// <summary>Una chiave API per un sistema esterno (§2: <c>X-Api-Key</c>) — ruolo sempre <c>sistema</c> (§4), mai altro.</summary>
public sealed class ChiaveApiOptions
{
    public required string Chiave { get; init; }
    public required string TenantId { get; init; }
    public string? Nome { get; init; }
}
