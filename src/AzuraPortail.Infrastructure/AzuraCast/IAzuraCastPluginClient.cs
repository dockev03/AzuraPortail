namespace AzuraPortail.Infrastructure.AzuraCast;

/// <summary>Plugin <c>azuraportail</c>, contrat version 1.</summary>
public interface IAzuraCastPluginClient
{
    Task<PluginHealth> GetHealthAsync(CancellationToken cancellationToken);

    Task PutPlanAsync(BroadcastPlan plan, CancellationToken cancellationToken);

    Task PutItemAsync(PlanItem item, CancellationToken cancellationToken);

    Task DeleteItemAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>File de l'AutoDJ, dans l'ordre de passage.</summary>
    Task<PluginQueue> GetQueueAsync(CancellationToken cancellationToken);

    /// <summary>Passages terminés après le curseur (null : depuis le début).</summary>
    Task<PlayPage> GetPlaysAsync(string? after, int limit, CancellationToken cancellationToken);
}
