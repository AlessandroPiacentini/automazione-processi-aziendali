using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Istruttoria.Persistenza.Modello;
using Microsoft.EntityFrameworkCore;

namespace GECO.Omni.Istruttoria.Persistenza;

/// <summary>
/// Implementazione EF Core di <see cref="IPraticaGenericaStore"/> (F3.1, ADR-04) — sostituisce lo store
/// in memoria della demo (<c>InMemoryPraticaGenericaStore</c>, prodotto) con un aggregato versionato su
/// database reale. Il contenuto grezzo dei documenti (<see cref="IArchivioDocumenti"/>) resta fuori dal
/// database — questo store legge/scrive solo la <see cref="PraticaGenerica"/> (metadati e campi
/// correnti, mai i byte).
/// </summary>
/// <param name="dbContextFactory">Una factory, non un <see cref="IstruttoriaDbContext"/> diretto: ogni operazione apre il proprio contesto — necessario per il retry-su-conflitto di <see cref="UpdateAsync"/> (ogni tentativo deve ripartire da una lettura fresca).</param>
/// <param name="time">Orologio per le date di creazione e modifica (default: quello di sistema).</param>
public sealed class PersistenzaPraticaGenericaStore(IIstruttoriaDbContextFactory dbContextFactory, TimeProvider? time = null) : IPraticaGenericaStore
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Tentativi massimi di <see cref="UpdateAsync"/> prima di rinunciare — un conflitto ripetuto oltre questa soglia è un sintomo (contesa patologica), non un'attesa infinita silenziosa.</summary>
    private const int TentativiMassimiAggiornamento = 8;

    private static readonly JsonSerializerOptions JsonOpzioni = new() { Converters = { new JsonStringEnumConverter() } };

    /// <inheritdoc/>
    public async Task<PraticaGenerica?> GetAsync(string tenantId, string praticaId, CancellationToken ct = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(ct);
        var entita = await CaricaAsync(db, tenantId, praticaId, ct);
        return entita is null ? null : AModello(entita);
    }

    /// <inheritdoc/>
    public async Task SaveAsync(PraticaGenerica pratica, CancellationToken ct = default)
    {
        await using var db = await dbContextFactory.CreateDbContextAsync(ct);
        var esistente = await CaricaAsync(db, pratica.TenantId, pratica.Id, ct);

        if (esistente is null)
        {
            db.Pratiche.Add(AEntitaNuova(pratica));
        }
        else
        {
            AggiornaEntita(esistente, pratica);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc/>
    public async Task<PraticaGenerica?> UpdateAsync(string tenantId, string praticaId, Func<PraticaGenerica, PraticaGenerica> aggiorna, CancellationToken ct = default)
    {
        // Retry-su-conflitto (non un'unica scrittura): il contratto della porta è "nessun aggiornamento
        // concorrente si perde", non "il secondo aggiornamento fallisce" — coerente con la doc di
        // IPraticaGenericaStore.UpdateAsync (più estrai_documento concorrenti sulla stessa pratica).
        // Il test di concorrenza di F3.1 verifica il meccanismo di conflitto un livello più sotto,
        // direttamente sul token VersioneRiga — vedi ConcorrenzaOttimisticaTests.
        for (var tentativo = 0; tentativo < TentativiMassimiAggiornamento; tentativo++)
        {
            await using var db = await dbContextFactory.CreateDbContextAsync(ct);
            var entita = await CaricaAsync(db, tenantId, praticaId, ct);
            if (entita is null)
                return null;

            var aggiornata = aggiorna(AModello(entita));
            AggiornaEntita(entita, aggiornata);

            try
            {
                await db.SaveChangesAsync(ct);
                return aggiornata;
            }
            catch (DbUpdateConcurrencyException) when (tentativo < TentativiMassimiAggiornamento - 1)
            {
                // un'altra scrittura ha vinto la corsa: si rilegge da capo e si riapplica `aggiorna`
                // sullo stato più recente, non su quello ormai superato.
            }
        }

        throw new InvalidOperationException($"'{praticaId}': troppi conflitti di concorrenza consecutivi su UpdateAsync ({TentativiMassimiAggiornamento} tentativi) — probabile contesa patologica, non un'attesa da assorbire in silenzio.");
    }

    /// <inheritdoc/>
    public async Task<Stream?> GetDocumentContentAsync(string tenantId, string praticaId, string documentoId, CancellationToken ct = default)
    {
        // Il contenuto grezzo NON vive in questo store (ADR-04) — chi vuole i byte usa
        // IArchivioDocumenti direttamente. Questa porta esiste ancora per compatibilità con i
        // consumatori esistenti (F2.9): qui restituiamo sempre null, non un'implementazione duplicata
        // dell'archivio — un secondo percorso che scrive gli stessi byte sarebbe la stessa classe di
        // difetto che F2.9 ha corretto (due fonti che possono divergere).
        await Task.CompletedTask;
        _ = (tenantId, praticaId, documentoId, ct);
        return null;
    }

    /// <inheritdoc/>
    public Task SaveDocumentContentAsync(string tenantId, string praticaId, string documentoId, Stream contenuto, CancellationToken ct = default)
    {
        throw new NotSupportedException(
            $"PersistenzaPraticaGenericaStore non scrive contenuto grezzo — usa IArchivioDocumenti " +
            $"(chiave tenantId='{tenantId}', praticaId='{praticaId}', documentoId='{documentoId}') " +
            "direttamente per i byte del documento (ADR-04).");
    }

    private static async Task<PraticaEntity?> CaricaAsync(IstruttoriaDbContext db, string tenantId, string praticaId, CancellationToken ct) =>
        await db.Pratiche
            .Include(p => p.Documenti)
            .FirstOrDefaultAsync(p => p.TenantId == tenantId && p.Id == praticaId, ct);

    private static PraticaGenerica AModello(PraticaEntity entita) => new(
        Id: entita.Id,
        TenantId: entita.TenantId,
        DefinizioneId: entita.DefinizioneId,
        Variante: entita.Variante,
        Documenti: entita.Documenti.Select(AModelloDocumento).ToList(),
        DataIstruttoria: entita.DataIstruttoria);

    private static DocumentoGenerico AModelloDocumento(DocumentoEntity d) => new(
        Id: d.Id,
        TipoDocumentoId: d.TipoDocumentoId,
        NomeFile: d.NomeFile,
        FormatoSorgente: d.Formato,
        Campi: string.IsNullOrEmpty(d.CampiJson)
            ? []
            : JsonSerializer.Deserialize<List<CampoEstrattoGenerico>>(d.CampiJson, JsonOpzioni) ?? []);

    private PraticaEntity AEntitaNuova(PraticaGenerica pratica)
    {
        var ora = _time.GetUtcNow();
        var entita = new PraticaEntity
        {
            Id = pratica.Id,
            TenantId = pratica.TenantId,
            DefinizioneId = pratica.DefinizioneId,
            Variante = pratica.Variante,
            VarianteOrigine = "dedotta",
            DataIstruttoria = pratica.DataIstruttoria,
            Stato = StatoPraticaValori.Bozza,
            CreataIl = ora,
            CreataDa = "sistema",
        };
        SincronizzaDocumenti(entita, pratica);
        return entita;
    }

    private void AggiornaEntita(PraticaEntity entita, PraticaGenerica pratica)
    {
        entita.DefinizioneId = pratica.DefinizioneId;
        entita.Variante = pratica.Variante;
        entita.DataIstruttoria = pratica.DataIstruttoria;
        SincronizzaDocumenti(entita, pratica);
        // Il token di concorrenza (ADR-04) va incrementato qui, in applicazione: SQLite e PostgreSQL
        // non hanno un rowversion nativo come SQL Server, quindi il "cambia sempre ad ogni scrittura"
        // che rende il confronto EF significativo dev'essere esplicito, non implicito nel provider.
        unchecked { entita.VersioneRiga++; }
    }

    private void SincronizzaDocumenti(PraticaEntity entita, PraticaGenerica pratica)
    {
        var ora = _time.GetUtcNow();
        var idAttesi = pratica.Documenti.Select(d => d.Id).ToHashSet();

        entita.Documenti.RemoveAll(d => !idAttesi.Contains(d.Id));

        foreach (var doc in pratica.Documenti)
        {
            var campiJson = JsonSerializer.Serialize(doc.Campi, JsonOpzioni);
            var esistente = entita.Documenti.FirstOrDefault(d => d.Id == doc.Id);
            if (esistente is null)
            {
                entita.Documenti.Add(new DocumentoEntity
                {
                    Id = doc.Id,
                    PraticaId = entita.Id,
                    TipoDocumentoId = doc.TipoDocumentoId,
                    TipoOrigine = "confermato",
                    NomeFile = doc.NomeFile,
                    Formato = doc.FormatoSorgente,
                    RifArchivio = doc.Id, // chiave opaca (F2.9): coincide con l'id documento, mai il nome file
                    Stato = "attivo",
                    CaricatoIl = ora,
                    CaricatoDa = "sistema",
                    CampiJson = campiJson,
                });
            }
            else
            {
                esistente.TipoDocumentoId = doc.TipoDocumentoId;
                esistente.NomeFile = doc.NomeFile;
                esistente.Formato = doc.FormatoSorgente;
                esistente.CampiJson = campiJson;
            }
        }
    }
}
