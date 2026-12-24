namespace AzuraPortail.Core.Playout;

public static class AirEventType
{
    public const string Marker = "marker";
}

/// <summary>Repère posé pendant l'antenne, par exemple un marqueur du studio (STU-06).</summary>
public sealed class AirEvent : StationEntity
{
    public const int MaxLabelLength = 200;

    /// <summary>Choisi par l'appareil : un renvoi ne compte qu'une fois.</summary>
    public required Guid EventId { get; init; }

    public required string Type { get; init; }

    public required DateTimeOffset At { get; init; }

    public string? Label { get; init; }

    public required string DeviceName { get; init; }
}
