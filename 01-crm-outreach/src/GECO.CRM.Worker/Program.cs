using GECO.CRM.Infrastructure.Persistence;
using GECO.CRM.Infrastructure.Repositories;
using GECO.CRM.Infrastructure.Verification;
using GECO.CRM.Worker.EmailPatterns;
using GECO.CRM.Worker.Health;
using GECO.CRM.Worker.Mailing;
using GECO.CRM.Worker.Predictions;
using GECO.CRM.Worker.Sequences;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddCrmPersistence(builder.Configuration.GetConnectionString("CrmDb")!);
builder.Services.AddCrmRepositories();
builder.Services.AddEmailVerification(builder.Configuration);

builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Outreach:Email:Smtp"));
builder.Services.Configure<ImapOptions>(builder.Configuration.GetSection("Outreach:Email:Imap"));
builder.Services.Configure<OutboundWorkerOptions>(builder.Configuration.GetSection("Outreach:Worker"));
builder.Services.Configure<InboundWorkerOptions>(builder.Configuration.GetSection("Outreach:InboundWorker"));
builder.Services.AddScoped<SmtpMailer>();
builder.Services.AddHostedService<OutboundMailWorker>();
builder.Services.AddHostedService<InboundMailWorker>();
builder.Services.AddHostedService<PredictionResolverWorker>();
builder.Services.AddHostedService<StuckRunWorker>();
builder.Services.AddHostedService<DomainEmailPatternWorker>();
builder.Services.AddHostedService<SequenceEngineWorker>();

var host = builder.Build();

if (builder.Configuration.GetValue("Database:AutoMigrate", true))
{
    await host.Services.MigrateCrmDatabaseAsync();
}

host.Run();
