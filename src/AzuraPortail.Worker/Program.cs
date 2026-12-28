using AzuraPortail.Infrastructure;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Security;
using AzuraPortail.Worker;
using Microsoft.Extensions.Options;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddPortalInfrastructure();
builder.Services.AddHostedService<JobWorker>();
builder.Services.AddHostedService<ArchiveWorker>();

var host = builder.Build();

// Réglage absent : refus de démarrer, plutôt que des e-mails en échec.
var environment = host.Services.GetRequiredService<IHostEnvironment>();
host.Services.GetRequiredService<SecretProtector>().RequireOwnKey(environment.IsDevelopment());
_ = host.Services.GetRequiredService<IOptions<PortalOptions>>().Value.Link("/");
host.Services.WarnOnRefusedAzuraCastAddress(
    host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("AzuraCast"));

await host.RunAsync();
