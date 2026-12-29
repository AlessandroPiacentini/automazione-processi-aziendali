namespace GECO.Corso.Import;

public sealed record CliArgs(string Command, Dictionary<string, string> Options, HashSet<string> Flags);

public static class Program
{
    private const string DefaultSource = @"C:\VideoCorso";
    private const string DefaultOut = @"C:\CorsoHLS";

    private static readonly HashSet<string> FlagNames = new(StringComparer.Ordinal) { "dry-run" };

    private const string Usage = """
        Uso:
          convert [--source "C:\VideoCorso"] [--out C:\CorsoHLS] [--only 2.3,P.1] [--encoder nvenc|x264|auto] [--dry-run]
          upload  --host utente@ip [--remote /srv/corso] [--out C:\CorsoHLS] [--only ...] [--port 22] [--key percorso]
          status  [--source ...] [--out ...]
        """;

    public static CliArgs? ParseArgs(string[] args)
    {
        if (args.Length == 0) return null;
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        var flags = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 1; i < args.Length; i++)
        {
            var a = args[i];
            if (!a.StartsWith("--", StringComparison.Ordinal)) return null;
            var name = a[2..];
            if (FlagNames.Contains(name)) { flags.Add(name); continue; }
            if (i + 1 >= args.Length) return null;
            options[name] = args[++i];
        }
        return new CliArgs(args[0].ToLowerInvariant(), options, flags);
    }

    public static async Task<int> Main(string[] args)
    {
        var cli = ParseArgs(args);
        if (cli is null || cli.Command is not ("convert" or "upload" or "status"))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        string Opt(string name, string def) => cli.Options.TryGetValue(name, out var v) ? v : def;

        try
        {
            var outDir = Opt("out", DefaultOut);
            switch (cli.Command)
            {
                case "status":
                    foreach (var line in StatusCommand.Build(Opt("source", DefaultSource), outDir)) Console.WriteLine(line);
                    return 0;

                case "convert":
                {
                    var runner = new ProcessRunner();
                    var conv = new Converter(runner, ToolLocator.Find("ffmpeg"), ToolLocator.Find("ffprobe"), Console.Out);
                    return await conv.RunAsync(new ConvertOptions(
                        Opt("source", DefaultSource), outDir,
                        LessonFolderParser.ParseOnly(Opt("only", "")),
                        Opt("encoder", "auto"), cli.Flags.Contains("dry-run")), cts.Token);
                }

                case "upload":
                {
                    if (!cli.Options.TryGetValue("host", out var host))
                    {
                        Console.Error.WriteLine("Manca --host utente@ip.\n" + Usage);
                        return 2;
                    }
                    var port = int.TryParse(Opt("port", "22"), out var p) ? p : -1;
                    var up = new Uploader(new ProcessRunner(), Console.Out);
                    return await up.RunAsync(new UploadOptions(
                        host, Opt("remote", "/srv/corso"), outDir,
                        LessonFolderParser.ParseOnly(Opt("only", "")),
                        port, cli.Options.GetValueOrDefault("key")), cts.Token);
                }
            }
            return 2;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Interrotto.");
            return 130;
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }
    }
}
