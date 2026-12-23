using AzuraPortail.Infrastructure;
using AzuraPortail.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddPortalInfrastructure();
builder.Services.AddHostedService<JobWorker>();

await builder.Build().RunAsync();
