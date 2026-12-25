namespace AzuraPortail.Core.Plays;

/// <summary>Nombre de connectés relevé à un instant donné, H24 comme direct (PUB-09).</summary>
public sealed class ListenerSample : StationEntity
{
    public required DateTimeOffset At { get; init; }

    public required int Listeners { get; init; }

    /// <summary>AzuraCast voyait un direct à cet instant.</summary>
    public required bool IsLive { get; init; }
}
