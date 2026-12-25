using AzuraPortail.Infrastructure;
using AzuraPortail.Infrastructure.Security;
using AzuraPortail.Worker;
using Microsoft.Extensions.Options;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddPortalInfrastructure();
builder.Services.AddHostedService<JobWorker>();
builder.Services.AddHostedService<ArchiveWorker>();

var host = builder.Build();

// Réglage absent : refus de démarrer, plutôt que des e-mails en échec.
host.Services.GetRequiredService<SecretProtector>();
_ = host.Services.GetRequiredService<IOptions<PortalOptions>>().Value.Link("/");

await host.RunAsync();
