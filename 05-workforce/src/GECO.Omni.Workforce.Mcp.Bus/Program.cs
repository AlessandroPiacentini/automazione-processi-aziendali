using GECO.Omni.Mcp.Abstractions;
using GECO.Omni.Mcp.Server.Extensions;
using GECO.Omni.Mcp.Transport.Stdio;
using GECO.Omni.Workforce.Domain;
using GECO.Omni.Workforce.Mcp.Bus;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// MCP su stdio è JSON in UTF-8. Il trasporto di Omni legge Console.In e scrive Console.Out con il code page del sistema
// (su Windows OEM, non UTF-8): senza questo, accenti e frecce nel testo degli agenti arrivano storpiati.
Console.InputEncoding = new System.Text.UTF8Encoding(false);
Console.OutputEncoding = new System.Text.UTF8Encoding(false);

BusConnection connection;
try
{
    connection = BusConnection.FromEnvironment(Environment.GetEnvironmentVariable);
}
catch (ArgumentException ex)
{
    // Il messaggio non contiene il token: stderr finisce nei log di Claude Code.
    Console.Error.WriteLine("geco-bus: " + ex.Message);
    return 2;
}

var builder = Host.CreateApplicationBuilder();
// stdout è il canale MCP: i log vanno tutti su stderr.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan }; // il timeout lo gestisce BusClient per chiamata
var client = new BusClient(http, connection);

builder.Services.AddSingleton<IMcpTransport>(sp => new StdioServerTransport(sp.GetRequiredService<ILogger<StdioServerTransport>>()));
builder.Services.AddMcpServer(o =>
{
    o.Name = "geco-bus";
    o.Version = "0.2.0";
});
foreach (var definition in BusToolDefinitions.All)
    builder.Services.AddSingleton<IMcpServerTool>(new ForwardingTool(definition, client));

await builder.Build().RunAsync();
return 0;
