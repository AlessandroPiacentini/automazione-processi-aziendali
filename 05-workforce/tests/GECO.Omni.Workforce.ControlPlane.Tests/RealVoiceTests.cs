using System.Diagnostics;
using GECO.Omni.Audio.Whisper;
using Microsoft.Extensions.Options;
using Xunit;
using Xunit.Abstractions;

namespace GECO.Omni.Workforce.ControlPlane.Tests;

/// <summary>
/// Un vocale VERO attraverso la catena di produzione: voce italiana di Windows → OGG/Opus (come i vocali di Telegram) → ffmpeg → Whisper (il modello si scarica al primo uso, ~150 MB).
/// Non gira nella pipeline (<c>Category=Integration</c>: serve ffmpeg, Windows e la rete la prima volta).
/// </summary>
[Trait("Category", "Integration")]
[Collection("Claude vero: una sessione alla volta")]
public sealed class RealVoiceTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wf-voice-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string? FindFfmpeg()
    {
        var link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", "ffmpeg.exe");
        if (File.Exists(link))
            return link;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            var candidate = Path.Combine(dir, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static void Run(string file, params string[] args)
    {
        var info = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        var err = p.StandardError.ReadToEndAsync();
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, $"{Path.GetFileName(file)}: {err.Result}");
    }

    /// <summary>Sintetizza la frase con la voce italiana di Windows (System.Speech) in un WAV.</summary>
    private void Speak(string text, string wav)
    {
        var script = "Add-Type -AssemblyName System.Speech; $s = New-Object System.Speech.Synthesis.SpeechSynthesizer; " +
                     "$v = $s.GetInstalledVoices() | Where-Object { $_.VoiceInfo.Culture.Name -eq 'it-IT' } | Select-Object -First 1; if (-not $v) { exit 3 }; " +
                     $"$s.SelectVoice($v.VoiceInfo.Name); $s.Rate = -1; $s.SetOutputToWaveFile('{wav}'); $s.Speak('{text}'); $s.Dispose()";
        Run("powershell.exe", "-NoProfile", "-Command", script);
    }

    [Fact]
    public async Task Un_vocale_italiano_in_formato_telegram_diventa_il_testo_giusto()
    {
        var ffmpeg = FindFfmpeg();
        if (ffmpeg is null || !OperatingSystem.IsWindows())
        {
            output.WriteLine("ffmpeg o la voce di Windows non disponibili: prova saltata.");
            return;
        }
        Directory.CreateDirectory(_dir);
        var wav = Path.Combine(_dir, "voce.wav");
        var ogg = Path.Combine(_dir, "voce.ogg");
        Speak("Sposta la riunione di domani alle quindici e avvisa il cliente.", wav);
        // i vocali di Telegram sono OGG con codec Opus
        Run(ffmpeg, "-hide_banner", "-loglevel", "error", "-y", "-i", wav, "-c:a", "libopus", "-b:a", "24k", ogg);
        Assert.True(new FileInfo(ogg).Length > 1000, "il vocale generato è vuoto");

        var whisper = new WhisperAudioTranscriber(Options.Create(new WhisperOptions { ModelSize = "base", Language = "it" }));
        var transcriber = new WhisperVoiceTranscriber(whisper, ffmpeg, "it");
        await using var stream = File.OpenRead(ogg);

        var text = await transcriber.TranscribeAsync(stream, "audio/ogg");

        output.WriteLine("Trascrizione: " + text);
        Assert.NotNull(text);
        var normalized = text!.ToLowerInvariant();
        Assert.Contains("riunione", normalized, StringComparison.Ordinal);
        Assert.Contains("domani", normalized, StringComparison.Ordinal);
        Assert.Contains("cliente", normalized, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Un_file_che_non_e_audio_non_produce_testo_ne_eccezioni_che_fermino_il_bot()
    {
        var ffmpeg = FindFfmpeg();
        if (ffmpeg is null)
            return;
        var whisper = new WhisperAudioTranscriber(Options.Create(new WhisperOptions { ModelSize = "base", Language = "it" }));
        var transcriber = new WhisperVoiceTranscriber(whisper, ffmpeg, "it");
        using var garbage = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("questo non è un file audio"));

        Assert.Null(await transcriber.TranscribeAsync(garbage, "audio/ogg"));
    }
}
