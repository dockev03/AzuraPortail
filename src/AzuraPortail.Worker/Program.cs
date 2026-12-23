using AzuraPortail.Infrastructure;
using AzuraPortail.Infrastructure.Security;
using AzuraPortail.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddPortalInfrastructure();
builder.Services.AddHostedService<JobWorker>();

var host = builder.Build();

// Clé absente : refus de démarrer, plutôt que des e-mails en échec.
host.Services.GetRequiredService<SecretProtector>();

await host.RunAsync();
