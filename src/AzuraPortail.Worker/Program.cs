using AzuraPortail.Infrastructure;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddPortalInfrastructure();

// Les traitements de fond arrivent avec la file de travaux (étape 00b).
await builder.Build().RunAsync();
