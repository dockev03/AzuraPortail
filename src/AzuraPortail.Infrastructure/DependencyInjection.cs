using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AzuraPortail.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Portal";

    public static IServiceCollection AddPortalInfrastructure(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContext<PortalDbContext>((provider, options) =>
        {
            var connectionString = provider.GetRequiredService<IConfiguration>()
                .GetConnectionString(ConnectionStringName)
                ?? throw new InvalidOperationException(
                    $"Chaîne de connexion '{ConnectionStringName}' absente.");
            options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();
        });

        services.TryAddSingleton(new JobOptions());
        services.AddScoped<JobQueue>();
        services.AddScoped<PeriodicJobScheduler>();
        services.AddSingleton<JobRunner>();
        services.AddJobHandler<PurgeFinishedJobs>(PurgeFinishedJobs.Type);
        services.AddSingleton(PeriodicJob.Daily(PurgeFinishedJobs.Type, PurgeFinishedJobs.Time));
        services.AddJobHandler<PurgeExpiredAccess>(PurgeExpiredAccess.Type);
        services.AddSingleton(PeriodicJob.Daily(PurgeExpiredAccess.Type, PurgeExpiredAccess.Time));
        services.AddJobHandler<PurgeAuditLog>(PurgeAuditLog.Type);
        services.AddSingleton(PeriodicJob.Daily(PurgeAuditLog.Type, PurgeAuditLog.Time));
        services.AddScoped<AuditActor>();
        services.AddScoped<AuditLog>();
        services.AddSingleton<PasswordHasher>();
        services.AddScoped<IOtpStatus, OtpNotAvailable>();
        services.AddScoped<InvitationService>();
        services.AddScoped<SessionService>();
        services.AddScoped<AccountService>();
        services.AddScoped<FirstAdminService>();
        services.AddAzuraCast();
        return services;
    }
}
