namespace AzuraPortail.Infrastructure.Jobs;

/// <summary>Réglages de la file.</summary>
public sealed record JobOptions
{
    public int Concurrency { get; init; } = 4;

    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan ScheduleInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Attente après une erreur de la file elle-même, base arrêtée par exemple.</summary>
    public TimeSpan ErrorDelay { get; init; } = TimeSpan.FromSeconds(5);

    public TimeSpan LeaseDuration { get; init; } = TimeSpan.FromMinutes(1);

    public TimeSpan LeaseRenewal { get; init; } = TimeSpan.FromSeconds(15);
}
