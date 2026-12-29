using Microsoft.Extensions.Options;

namespace GECO.Omni.Istruttoria.Persistenza;

/// <summary>
/// Implementazione su filesystem di <see cref="IArchivioDocumenti"/> (F3.1, ADR-04) — un file per
/// documento, sotto <c>{CartellaRadice}/{tenantId}/{praticaId}/{documentoId}</c>. Ogni segmento della
/// chiave è validato prima di comporre il percorso (nessun separatore di percorso, nessun <c>..</c>) —
/// stessa disciplina già in uso altrove nel repository per input che compongono un percorso su disco
/// (es. <c>Memory.Wiki.Storage.FileSystem</c>, sanificazione slug path-traversal-safe): qui gli id
/// arrivano dall'host attraverso <c>IAgenticContextProvider</c>/la pratica, non dall'output del modello,
/// ma un id di documento è comunque una stringa che finisce su disco — validarla è a costo quasi nullo
/// e chiude la classe di difetto per intero, non solo per il percorso oggi plausibile.
/// </summary>
public sealed class FileSystemArchivioDocumenti(IOptions<ArchivioDocumentiOptions> opzioni) : IArchivioDocumenti
{
    /// <inheritdoc/>
    public async Task<Stream?> LeggiAsync(string tenantId, string praticaId, string documentoId, CancellationToken ct = default)
    {
        var percorso = PercorsoFile(tenantId, praticaId, documentoId);
        if (!File.Exists(percorso))
            return null;

        var buffer = new MemoryStream();
        await using (var origine = File.OpenRead(percorso))
            await origine.CopyToAsync(buffer, ct);
        buffer.Position = 0;
        return buffer;
    }

    /// <inheritdoc/>
    public async Task ScriviAsync(string tenantId, string praticaId, string documentoId, Stream contenuto, CancellationToken ct = default)
    {
        var percorso = PercorsoFile(tenantId, praticaId, documentoId);
        Directory.CreateDirectory(Path.GetDirectoryName(percorso)!);

        // File temporaneo + rinomina atomica: uno scrittore che fallisce a metà non lascia un file
        // parzialmente scritto sotto il nome definitivo — un lettore concorrente vede il file vecchio
        // (se esisteva) o niente, mai un file troncato.
        var percorsoTemp = percorso + $".tmp-{Guid.NewGuid():N}";
        try
        {
            await using (var destinazione = File.Create(percorsoTemp))
                await contenuto.CopyToAsync(destinazione, ct);
            File.Move(percorsoTemp, percorso, overwrite: true);
        }
        catch
        {
            if (File.Exists(percorsoTemp))
                File.Delete(percorsoTemp);
            throw;
        }
    }

    /// <inheritdoc/>
    public Task EliminaAsync(string tenantId, string praticaId, string documentoId, CancellationToken ct = default)
    {
        var percorso = PercorsoFile(tenantId, praticaId, documentoId);
        if (File.Exists(percorso))
            File.Delete(percorso);
        return Task.CompletedTask;
    }

    private string PercorsoFile(string tenantId, string praticaId, string documentoId) =>
        Path.Combine(opzioni.Value.CartellaRadice, Segmento(tenantId, nameof(tenantId)), Segmento(praticaId, nameof(praticaId)), Segmento(documentoId, nameof(documentoId)));

    private static string Segmento(string valore, string nomeParametro)
    {
        if (string.IsNullOrWhiteSpace(valore))
            throw new ArgumentException("Valore vuoto o assente.", nomeParametro);
        if (valore.Contains("..", StringComparison.Ordinal) ||
            valore.Contains('/', StringComparison.Ordinal) ||
            valore.Contains('\\', StringComparison.Ordinal) ||
            Path.GetInvalidFileNameChars().Any(valore.Contains))
        {
            throw new ArgumentException($"'{valore}' non è un segmento di percorso valido (separatori o '..' non ammessi).", nomeParametro);
        }
        return valore;
    }
}
