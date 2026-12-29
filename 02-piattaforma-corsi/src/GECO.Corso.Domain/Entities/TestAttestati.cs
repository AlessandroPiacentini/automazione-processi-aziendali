using GECO.Corso.Domain.Enums;

namespace GECO.Corso.Domain.Entities;

/// <summary>Domanda a scelta multipla del test di una lezione.</summary>
public class DomandaTest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LezioneId { get; set; }
    public int Ordine { get; set; }
    public string Testo { get; set; } = "";
    /// <summary>Le risposte, nell'ordine in cui si mostrano.</summary>
    public List<string> Opzioni { get; set; } = [];
    /// <summary>Indice della risposta giusta in <see cref="Opzioni"/>.</summary>
    public int Corretta { get; set; }
    public string? Spiegazione { get; set; }
}

/// <summary>Una risposta com'era al momento della prova: se poi le domande cambiano, lo storico resta quello.</summary>
public record RispostaData(string Domanda, List<string> Opzioni, int Corretta, int? Scelta, string? Spiegazione)
{
    public bool Giusta => Scelta == Corretta;
}

/// <summary>Un test consegnato da uno studente.</summary>
public class ProvaTest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid StudenteId { get; set; }
    public Guid LezioneId { get; set; }
    public DateTime SvoltaIl { get; set; }
    public int Giuste { get; set; }
    public int Totale { get; set; }
    public List<RispostaData> Risposte { get; set; } = [];
    public int Percentuale => Totale == 0 ? 0 : (int)Math.Round(100.0 * Giuste / Totale);
}

/// <summary>Le competenze di un modulo come scritte sull'attestato.</summary>
public record CompetenzeModulo(string Modulo, List<string> Voci);

/// <summary>Attestato di completamento emesso: è una fotografia, resta valido anche se poi il corso cambia.</summary>
public class Attestato
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid StudenteId { get; set; }
    /// <summary>Codice di verifica stampato sul PDF.</summary>
    public string Codice { get; set; } = "";
    public string Nome { get; set; } = "";
    public Piano Piano { get; set; }
    public DateTime EmessoIl { get; set; }
    public List<CompetenzeModulo> Competenze { get; set; } = [];
}
