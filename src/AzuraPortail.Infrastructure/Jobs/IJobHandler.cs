using Microsoft.Extensions.DependencyInjection;

namespace AzuraPortail.Infrastructure.Jobs;

/// <summary>
/// Traite un type de travail. Doit être idempotent : après un arrêt brutal, le même travail est rejoué.
/// </summary>
public interface IJobHandler
{
    Task HandleAsync(Job job, CancellationToken cancellationToken);
}

public static class JobHandlerRegistration
{
    public static IServiceCollection AddJobHandler<THandler>(this IServiceCollection services, string type)
        where THandler : class, IJobHandler =>
        services.AddKeyedScoped<IJobHandler, THandler>(type);
}
