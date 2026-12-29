namespace GECO.Corso.Infrastructure;

public class CorsoOptions
{
    public const string Section = "Corso";

    /// <summary>Base dei link nelle email (mai dall'header Host). Es. https://corso.example.com</summary>
    public string BaseUrl { get; set; } = "http://localhost:5080";
    public string VideoRoot { get; set; } = "data/video";
    public string AllegatiRoot { get; set; } = "data/allegati";
    /// <summary>Cartella di lavoro per i caricamenti dal pannello (sorgenti in attesa di conversione).</summary>
    public string LavoroRoot { get; set; } = "data/lavoro";
    /// <summary>Percorsi di ffmpeg/ffprobe; vuoti = si cercano nel PATH.</summary>
    public string? FfmpegPath { get; set; }
    public string? FfprobePath { get; set; }
    /// <summary>Preset x264 sul server (niente GPU): "fast" è un buon compromesso tra tempo e qualità.</summary>
    public string X264Preset { get; set; } = "fast";
    /// <summary>Se vero, dopo la conversione il poster è un fotogramma del video (e vi compare il volto di chi parla). Di default no: la copertina si carica dal pannello.</summary>
    public bool PosterDaVideo { get; set; }
    public string? AdminEmail { get; set; }
}

public class VideoTokenOptions
{
    public const string Section = "VideoToken";

    /// <summary>Chiave HMAC, almeno 32 byte (VIDEO_TOKEN_KEY).</summary>
    public string Key { get; set; } = "";
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromHours(5);
}

public class SmtpOptions
{
    public const string Section = "Smtp";

    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? User { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "Italian AI Specialist";
    public bool Configured => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(FromAddress);
}
