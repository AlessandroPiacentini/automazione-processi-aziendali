using GECO.Corso.Domain.Enums;

namespace GECO.Corso.Domain.Entities;

public class Modulo
{
    public Guid Id { get; private set; }
    /// <summary>"0".."6" oppure una lettera maiuscola ("P", "V", ...).</summary>
    public string Codice { get; private set; } = "";
    public string Titolo { get; set; } = "";
    public int Ordine { get; set; }
    public List<Lezione> Lezioni { get; private set; } = new();
    /// <summary>Nome del file della copertina in VideoRoot/_copertine (scelta dall'admin). Se manca, la home usa un segnaposto.</summary>
    public string? Copertina { get; private set; }

    public void ImpostaCopertina(string? file) => Copertina = file;
    public void ImpostaCodice(string codice) => Codice = codice;

    private Modulo() { }

    public static Modulo Create(string codice, string titolo, int ordine)
        => new() { Id = Guid.NewGuid(), Codice = codice, Titolo = titolo, Ordine = ordine };
}

public class Lezione
{
    public Guid Id { get; private set; }
    public Guid ModuloId { get; private set; }
    public Modulo? Modulo { get; private set; }
    /// <summary>Es. "2.3" o "P.1". Univoco. È solo l'etichetta mostrata: i file stanno sotto <see cref="Cartella"/>.</summary>
    public string Numero { get; private set; } = "";
    /// <summary>
    /// Chiave stabile dei file della lezione (video HLS, poster, allegati). Non cambia mai quando la lezione
    /// viene rinumerata o spostata: per le lezioni importate dal PC è il numero originale (es. "2.3").
    /// </summary>
    public string Cartella { get; private set; } = "";
    public string Titolo { get; set; } = "";
    public string? Descrizione { get; set; }
    /// <summary>Competenze che la lezione dà, una per riga: finiscono sull'attestato.</summary>
    public string? Competenze { get; set; }
    public int? DurataSecondi { get; set; }
    public Piano PianoMinimo { get; set; } = Piano.Base;
    /// <summary>Cartella HLS sotto VideoRoot (es. "2.3"). Null = lezione senza video.</summary>
    public string? CartellaHls { get; set; }
    public string? FileSottotitoli { get; set; }
    /// <summary>Riservato a un eventuale servizio video esterno; vuoto per ora.</summary>
    public string? IdVideoEsterno { get; set; }
    public bool Pubblicata { get; set; }
    public int Ordine { get; set; }
    public string? ManifestHash { get; set; }
    public DateTime? ImportataIl { get; set; }
    public List<Allegato> Allegati { get; private set; } = new();

    private Lezione() { }

    public static Lezione Create(Modulo modulo, string numero, string titolo, Piano pianoMinimo, int ordine)
        => new()
        {
            Id = Guid.NewGuid(),
            ModuloId = modulo.Id,
            Numero = numero,
            Cartella = numero,
            Titolo = titolo,
            PianoMinimo = pianoMinimo,
            Ordine = ordine,
            Pubblicata = false,
        };

    /// <summary>Nuova lezione creata dal pannello: la cartella dei file è un id casuale, indipendente dal numero.</summary>
    public static Lezione CreaDaPannello(Modulo modulo, string numero, string titolo, Piano pianoMinimo, int ordine)
    {
        var l = Create(modulo, numero, titolo, pianoMinimo, ordine);
        l.Cartella = "l" + Guid.NewGuid().ToString("N")[..10];
        return l;
    }

    public bool HaVideo => !string.IsNullOrEmpty(CartellaHls);

    public void ImpostaNumero(string numero) => Numero = numero;
    public void SpostaIn(Modulo modulo) { ModuloId = modulo.Id; Modulo = modulo; }
    public void ImpostaCartella(string cartella) => Cartella = cartella;
}

public class Allegato
{
    public Guid Id { get; private set; }
    public Guid LezioneId { get; private set; }
    public Lezione? Lezione { get; private set; }
    public string NomeVisualizzato { get; set; } = "";
    public string NomeFileDownload { get; set; } = "";
    /// <summary>Relativo ad AllegatiRoot, es. "1.3/progetto-calcolatrice.zip".</summary>
    public string PercorsoRelativo { get; set; } = "";
    public long DimensioneByte { get; set; }
    public int Ordine { get; set; }

    private Allegato() { }

    public static Allegato Create(Guid lezioneId, string nomeVisualizzato, string nomeDownload, string percorso, long dimensione, int ordine)
        => new()
        {
            Id = Guid.NewGuid(),
            LezioneId = lezioneId,
            NomeVisualizzato = nomeVisualizzato,
            NomeFileDownload = nomeDownload,
            PercorsoRelativo = percorso,
            DimensioneByte = dimensione,
            Ordine = ordine,
        };
}

public class Avanzamento
{
    public Guid StudenteId { get; private set; }
    public Guid LezioneId { get; private set; }
    /// <summary>Massima posizione raggiunta (secondi).</summary>
    public int SecondiVisti { get; set; }
    /// <summary>Ultima posizione, per "riprendi da qui".</summary>
    public int UltimaPosizione { get; set; }
    public DateTime AggiornatoIl { get; set; }
    public DateTime? CompletataIl { get; set; }

    private Avanzamento() { }

    public static Avanzamento Create(Guid studenteId, Guid lezioneId, DateTime adesso)
        => new() { StudenteId = studenteId, LezioneId = lezioneId, AggiornatoIl = adesso };
}

public class Evento
{
    public Guid Id { get; private set; }
    public Guid? StudenteId { get; private set; }
    public TipoEvento Tipo { get; private set; }
    public Guid? LezioneId { get; private set; }
    public DateTime Quando { get; private set; }
    /// <summary>Testo breve. Mai token, password o link.</summary>
    public string? Dettaglio { get; private set; }

    private Evento() { }

    public static Evento Create(TipoEvento tipo, DateTime quando, Guid? studenteId = null, Guid? lezioneId = null, string? dettaglio = null)
        => new()
        {
            Id = Guid.NewGuid(),
            Tipo = tipo,
            Quando = quando,
            StudenteId = studenteId,
            LezioneId = lezioneId,
            Dettaglio = dettaglio is { Length: > 200 } ? dettaglio[..200] : dettaglio,
        };
}
