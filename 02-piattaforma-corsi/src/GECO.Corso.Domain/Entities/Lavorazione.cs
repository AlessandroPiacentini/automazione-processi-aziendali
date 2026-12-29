namespace GECO.Corso.Domain.Entities;

public enum StatoLavorazione
{
    InCoda = 1,
    InCorso = 2,
    Completata = 3,
    Errore = 4,
}

/// <summary>Conversione di un video caricato dal pannello (ffmpeg, in coda, una alla volta).</summary>
public class Lavorazione
{
    public Guid Id { get; private set; }
    public Guid LezioneId { get; private set; }
    public StatoLavorazione Stato { get; set; }
    public int Percentuale { get; set; }
    /// <summary>Errore (testo breve) o nota di avanzamento.</summary>
    public string? Messaggio { get; set; }
    public string NomeFile { get; private set; } = "";
    public long DimensioneByte { get; private set; }
    public DateTime CreataIl { get; private set; }
    public DateTime? IniziataIl { get; set; }
    public DateTime? FinitaIl { get; set; }

    private Lavorazione() { }

    public static Lavorazione Create(Guid lezioneId, string nomeFile, long dimensione, DateTime adesso)
        => new() { Id = Guid.NewGuid(), LezioneId = lezioneId, NomeFile = nomeFile, DimensioneByte = dimensione, Stato = StatoLavorazione.InCoda, CreataIl = adesso };
}
