namespace GECO.Omni.Istruttoria.Persistenza.Modello;

// CS1591 disabilitato per l'intero file: le entità EF sono pubbliche solo perché esposte da DbSet<T>
// su IstruttoriaDbContext (C# richiede che un tipo esposto da un membro pubblico sia esso stesso
// pubblico) — non fanno parte del contratto pubblico che un consumatore del pacchetto usa
// direttamente (quello è IPraticaGenericaStore/IArchivioDocumenti). Documentare ogni singola colonna
// qui duplicherebbe la spiegazione già data una volta, a livello di classe, per ciascuna tabella.
#pragma warning disable CS1591

/// <summary>
/// Vocabolario chiuso degli stati di una pratica (04-architettura-prodotto.md §6, diagramma degli
/// stati) — stringa grezza sul database (stesso principio dei vocabolari di
/// <c>Istruttoria.Abstractions</c>, es. <c>GravitaValori</c>: una riga scritta da una versione futura
/// del prodotto con uno stato nuovo resta leggibile, non fallisce la deserializzazione di un enum).
/// </summary>
public static class StatoPraticaValori
{
    public const string Bozza = "bozza";
    public const string InElaborazione = "in-elaborazione";
    public const string InRevisione = "in-revisione";
    public const string Errore = "errore";
    public const string Decisa = "decisa";
    public const string Cancellata = "cancellata";
    public static readonly IReadOnlyList<string> Tutti = [Bozza, InElaborazione, InRevisione, Errore, Decisa, Cancellata];
}

/// <summary>Una pratica in istruttoria (04-architettura-prodotto.md §6, tabella <c>pratiche</c>) — l'aggregato versionato di ADR-04.</summary>
public sealed class PraticaEntity
{
    public required string Id { get; set; }
    public required string TenantId { get; set; }
    public string? RiferimentoEsterno { get; set; }
    public required string DefinizioneId { get; set; }
    public required string Variante { get; set; }

    /// <summary><c>"dedotta"</c> o <c>"confermata"</c> (spec §3.4).</summary>
    public required string VarianteOrigine { get; set; }

    /// <summary>Fatto immutabile della pratica, mai ricalcolato dall'orologio — vedi <c>PraticaGenerica.DataIstruttoria</c> (Istruttoria.Abstractions).</summary>
    public required DateOnly DataIstruttoria { get; set; }

    public required string Stato { get; set; }
    public required DateTimeOffset CreataIl { get; set; }
    public required string CreataDa { get; set; }

    /// <summary>Token di concorrenza ottimistica (ADR-04): incrementato ad ogni scrittura da <see cref="PersistenzaPraticaGenericaStore"/>, mai dal chiamante.</summary>
    public uint VersioneRiga { get; set; }

    public List<DocumentoEntity> Documenti { get; set; } = [];
    public List<EsecuzioneEntity> Esecuzioni { get; set; } = [];
    public List<CorrezioneEntity> Correzioni { get; set; } = [];
    public List<DecisioneEntity> Decisioni { get; set; } = [];
}

/// <summary>Un documento caricato su una pratica (§6, tabella <c>documenti</c>). Il contenuto grezzo NON è qui — vive in <see cref="RifArchivio"/>, letto/scritto tramite <c>IArchivioDocumenti</c> (ADR-04).</summary>
public sealed class DocumentoEntity
{
    public required string Id { get; set; }
    public required string PraticaId { get; set; }
    public required string TipoDocumentoId { get; set; }

    /// <summary><c>"classificato"</c> (dedotto dal classificatore) o <c>"confermato"</c> (dall'utente).</summary>
    public required string TipoOrigine { get; set; }

    public decimal? ClassificazioneConfidenza { get; set; }
    public required string NomeFile { get; set; }
    public required string Formato { get; set; }
    public int? Pagine { get; set; }
    public string? Sha256 { get; set; }

    /// <summary>Riferimento opaco al contenuto in <c>IArchivioDocumenti</c> — mai un percorso letterale o il nome file (F2.9: id opachi, non derivati dal nome).</summary>
    public required string RifArchivio { get; set; }

    /// <summary><c>"attivo"</c>, <c>"sostituito"</c> o <c>"rimosso"</c>.</summary>
    public required string Stato { get; set; }

    public string? SostituisceDocumentoId { get; set; }
    public required DateTimeOffset CaricatoIl { get; set; }
    public required string CaricatoDa { get; set; }

    /// <summary>
    /// I campi estratti CORRENTI del documento (<c>DocumentoGenerico.Campi</c>, Istruttoria.Abstractions),
    /// come JSON — mirror per il round-trip di <c>IPraticaGenericaStore</c>, distinto dalla
    /// tabella <c>campi_estratti</c> (storico per-esecuzione, §6): <c>PraticaGenerica</c> è uno snapshot
    /// di lavoro senza nozione di esecuzione, non l'audit trail completo. F3.2+ scriverà anche
    /// <c>campi_estratti</c> quando l'host collegherà davvero l'orchestratore a esecuzioni tracciate;
    /// questa colonna resta la fonte per chi legge/scrive tramite la porta esistente.
    /// </summary>
    public string? CampiJson { get; set; }

    public PraticaEntity? Pratica { get; set; }
}

/// <summary>Un'esecuzione dell'istruttoria su una pratica (§6, tabella <c>esecuzioni</c>) — completa o ricalcolo (ADR-05).</summary>
public sealed class EsecuzioneEntity
{
    public required string Id { get; set; }
    public required string PraticaId { get; set; }
    public required int Numero { get; set; }

    /// <summary><c>"completa"</c> o <c>"ricalcolo"</c> (ADR-05: un ricalcolo ripete solo i passi deterministici, zero chiamate al modello).</summary>
    public required string Tipo { get; set; }

    public string? Motivo { get; set; }
    public required DateTimeOffset AvviataIl { get; set; }
    public DateTimeOffset? ConclusaIl { get; set; }
    public required string Stato { get; set; }

    /// <summary>ADR-07: impronta SHA-256 di definizione/policy/provider/versioni per questa esecuzione, come JSON.</summary>
    public string? ImprontaConfigurazioneJson { get; set; }

    public int? TokenInput { get; set; }
    public int? TokenOutput { get; set; }
    public decimal? CostoStimato { get; set; }

    public PraticaEntity? Pratica { get; set; }
    public List<CampoEstrattoEntity> CampiEstratti { get; set; } = [];
    public List<EsitoControlloEntity> EsitiControlli { get; set; } = [];
    public List<EsitoPassoEntity> EsitiPassi { get; set; } = [];
    public List<EsitoCalcoloEntity> EsitiCalcoli { get; set; } = [];
    public EsitoPraticaEntity? EsitoPratica { get; set; }
}

/// <summary>Un campo estratto da un documento in un'esecuzione (§6, tabella <c>campi_estratti</c>) — provenienza completa, mai un valore senza tracciato.</summary>
public sealed class CampoEstrattoEntity
{
    public required long Id { get; set; }
    public required string EsecuzioneId { get; set; }
    public required string DocumentoId { get; set; }
    public required string Nome { get; set; }
    public string? Valore { get; set; }
    public string? TestoOriginale { get; set; }
    public decimal? Confidenza { get; set; }
    public int? Pagina { get; set; }
    public decimal? X { get; set; }
    public decimal? Y { get; set; }
    public decimal? W { get; set; }
    public decimal? H { get; set; }
    public string? MetodoLocalizzazione { get; set; }
    public required string Stato { get; set; }
    public string? GravitaValidatore { get; set; }
    public string? Nota { get; set; }
    public required string TipoFonte { get; set; }

    public EsecuzioneEntity? Esecuzione { get; set; }
}

/// <summary>Una correzione manuale di un campo (§6, tabella <c>correzioni</c>) — ADR-05: fatto immutabile, mai una sovrascrittura del valore estratto.</summary>
public sealed class CorrezioneEntity
{
    public required long Id { get; set; }
    public required string PraticaId { get; set; }
    public string? DocumentoId { get; set; }
    public required string NomeCampo { get; set; }
    public string? ValoreOriginale { get; set; }
    public required string ValoreCorretto { get; set; }
    public required string Motivazione { get; set; }
    public required string Autore { get; set; }
    public required DateTimeOffset Data { get; set; }
    public string? EsecuzioneRicalcoloId { get; set; }

    public PraticaEntity? Pratica { get; set; }
}

/// <summary>Esito di un confronto/controllo eseguito in un'esecuzione (§6, tabella <c>esiti_controlli</c>).</summary>
public sealed class EsitoControlloEntity
{
    public required long Id { get; set; }
    public required string EsecuzioneId { get; set; }
    public required string ConfrontoId { get; set; }
    public required string Esito { get; set; }
    public required string Gravita { get; set; }
    public required string Famiglia { get; set; }
    public string? Dettaglio { get; set; }
    public string? CampiJson { get; set; }

    public EsecuzioneEntity? Esecuzione { get; set; }
}

/// <summary>Esito di un passo della pipeline (aml/giudice/completezza/...) per un'esecuzione (§6, tabella <c>esiti_passi</c>) — chiave composita (EsecuzioneId, Passo).</summary>
public sealed class EsitoPassoEntity
{
    public required string EsecuzioneId { get; set; }
    public required string Passo { get; set; }

    /// <summary><c>"eseguito"</c>/<c>"non_eseguito"</c>/<c>"errore"</c> — mai "superato" per un controllo non eseguito (regola di onestà).</summary>
    public required string Stato { get; set; }

    public string? DatiJson { get; set; }

    public EsecuzioneEntity? Esecuzione { get; set; }
}

/// <summary>Esito di un calcolo di dominio per un'esecuzione (§6, tabella <c>esiti_calcoli</c>) — chiave composita (EsecuzioneId, CalcoloId).</summary>
public sealed class EsitoCalcoloEntity
{
    public required string EsecuzioneId { get; set; }
    public required string CalcoloId { get; set; }
    public string? PassaggiJson { get; set; }
    public string? UsciteJson { get; set; }
    public string? Motivo { get; set; }

    public EsecuzioneEntity? Esecuzione { get; set; }
}

/// <summary>L'esito finale di un'esecuzione (§6, tabella <c>esiti_pratica</c>) — "esito uno, cause tutte": una riga per esecuzione, chiave = EsecuzioneId.</summary>
public sealed class EsitoPraticaEntity
{
    public required string EsecuzioneId { get; set; }
    public required string Classe { get; set; }
    public required string Titolo { get; set; }
    public required string Motivazione { get; set; }
    public string? CauseJson { get; set; }
    public string? SegnalazioniJson { get; set; }
    public string? InformazioniJson { get; set; }

    public EsecuzioneEntity? Esecuzione { get; set; }
}

/// <summary>La decisione dell'operatore su una pratica (§6, tabella <c>decisioni</c>) — mai prodotta dal sistema.</summary>
public sealed class DecisioneEntity
{
    public required string Id { get; set; }
    public required string PraticaId { get; set; }
    public required string EsecuzioneId { get; set; }

    /// <summary><c>"approvata"</c>/<c>"respinta"</c>/<c>"integrazione_richiesta"</c>.</summary>
    public required string Esito { get; set; }

    public string? Motivazione { get; set; }
    public required string Autore { get; set; }
    public required DateTimeOffset Data { get; set; }

    public PraticaEntity? Pratica { get; set; }
}
