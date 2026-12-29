using GECO.Omni.Workforce.ControlPlane;
using Microsoft.Extensions.Configuration;

// Configurazione: appsettings.json, appsettings.Local.json (accanto all'eseguibile, mai nel repository), variabili Workforce__*.
// Il token del bot arriva da una variabile d'ambiente (Workforce__Telegram__BotToken), mai da un file versionato.
var configuration = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddJsonFile("appsettings.Local.json", optional: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args)
    .Build();

var settings = configuration.GetSection("Workforce").Get<WorkforceSettings>() ?? new WorkforceSettings();

// I commit degli agenti non portano il nome del proprietario della macchina (le variabili le eredita Claude Code e, da lui, git).
GECO.Omni.Workforce.Domain.AgentGitIdentity.Apply(settings.AgentGitName, settings.AgentGitEmail);
settings.ResolveSecrets();
settings.ResolveClaudePath();

try
{
    var app = ControlPlaneApp.Build(settings, args: args);
    await app.RunAsync();
    return 0;
}
catch (ControlPlaneStartupException ex)
{
    Console.Error.WriteLine("GECO.Workforce: " + ex.Message);
    return 2;
}
