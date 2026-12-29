namespace GECO.Omni.Istruttoria.Persistenza;

/// <summary>Opzioni di <see cref="FileSystemArchivioDocumenti"/> (F3.1) — percorso solo da configurazione, mai un letterale nel codice (CLAUDE.md prodotto, regola "percorsi di dati").</summary>
public sealed class ArchivioDocumentiOptions
{
    /// <summary>Cartella radice dell'archivio — un volume nel POC (04-architettura-prodotto.md §7). Deve esistere o essere creabile dal processo.</summary>
    public required string CartellaRadice { get; set; }
}
