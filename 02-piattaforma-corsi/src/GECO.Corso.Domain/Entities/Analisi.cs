namespace GECO.Corso.Domain.Entities;

/// <summary>Larghezza, in secondi, di un "pezzetto" di video nelle statistiche (mappa di calore).</summary>
public static class Analisi
{
    public const int SecondiPerBin = 5;
    public static int Bin(double secondi) => (int)Math.Max(0, Math.Floor(secondi / SecondiPerBin));
}

/// <summary>Una visione di un video, dall'apertura del lettore alla chiusura: quanto è stato guardato davvero e come.</summary>
public class SessioneVideo
{
    public Guid Id { get; set; }
    public Guid StudenteId { get; set; }
    public Guid LezioneId { get; set; }
    public DateTime Inizio { get; set; }
    public DateTime Ultimo { get; set; }
    /// <summary>Secondi di riproduzione reale (non conta i salti in avanti).</summary>
    public double SecondiGuardati { get; set; }
    /// <summary>Somma di (secondi × velocità): divisa per SecondiGuardati dà la velocità media.</summary>
    public double SecondiPerVelocita { get; set; }
    public int PosizioneMax { get; set; }
    public int Pause { get; set; }
    public int Salti { get; set; }
    public int Stalli { get; set; }
    public double SecondiStallo { get; set; }
    public int Errori { get; set; }
    public int? Altezza { get; set; }
    /// <summary>mobile, tablet o desktop.</summary>
    public string Dispositivo { get; set; } = "desktop";
    public int UltimoSeq { get; set; }
    public bool Finita { get; set; }
}

/// <summary>Quanti secondi uno studente ha guardato in un pezzetto di 5 secondi di una lezione. Più di 5 = l'ha rivisto.</summary>
public class VisioneBin
{
    public Guid StudenteId { get; set; }
    public Guid LezioneId { get; set; }
    public int Bin { get; set; }
    public float Secondi { get; set; }
}

/// <summary>Dove si salta: da quale pezzetto si parte (Verso = Partenza) e in quale si arriva (Verso = Arrivo). Aggregato, senza nomi.</summary>
public class SaltoBin
{
    public Guid LezioneId { get; set; }
    public int Bin { get; set; }
    public VersoSalto Verso { get; set; }
    public int Conteggio { get; set; }
}

public enum VersoSalto { Partenza = 0, Arrivo = 1 }

/// <summary>Contatore giornaliero anonimo (visite alla vetrina, clic sui piani): non si sa chi, solo quante volte.</summary>
public class ContatoreGiornaliero
{
    public string Giorno { get; set; } = "";   // yyyy-MM-dd
    public string Chiave { get; set; } = "";
    public int Valore { get; set; }
}
