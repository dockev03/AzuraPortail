using System.Text.Json.Serialization;

namespace AzuraPortail.Infrastructure.AzuraCast;

// Contrat docs/api/plugin-azuracast.md : noms en camelCase, instants en ISO 8601 UTC.

[JsonConverter(typeof(JsonStringEnumConverter<PlanItemKind>))]
public enum PlanItemKind
{
    [JsonStringEnumMemberName("ad_break")]
    AdBreak,

    [JsonStringEnumMemberName("segment")]
    Segment,

    [JsonStringEnumMemberName("fallback")]
    Fallback,

    [JsonStringEnumMemberName("clock")]
    Clock,

    [JsonStringEnumMemberName("voice_track")]
    VoiceTrack,
}

[JsonConverter(typeof(JsonStringEnumConverter<PlanItemMode>))]
public enum PlanItemMode
{
    [JsonStringEnumMemberName("soft")]
    Soft,

    [JsonStringEnumMemberName("strict")]
    Strict,
}

public sealed record PlanItem(
    Guid Id,
    PlanItemKind Kind,
    DateTimeOffset DueAt,
    DateTimeOffset WindowEnd,
    PlanItemMode Mode,
    int Priority,
    IReadOnlyList<string> Media);

public sealed record BroadcastPlan(
    int Version,
    long Revision,
    DateTimeOffset From,
    DateTimeOffset To,
    IReadOnlyList<PlanItem> Items);

/// <param name="AutoCue">AutoCue actif sur la station. Nul : plugin d'avant la 0.7.0.</param>
public sealed record PluginHealth(
    string PluginVersion,
    string AzuracastVersion,
    long PlanRevision,
    IReadOnlyList<string> Capabilities,
    bool? AutoCue = null);

/// <summary>
/// Passage terminé. <paramref name="MediaPosition"/> commence à 0. <paramref name="MediaId"/> est nul pour un
/// titre du direct ou un fichier supprimé.
/// </summary>
public sealed record PluginPlay(
    long HistoryId,
    Guid? PlanItemId,
    int? MediaPosition,
    string? MediaId,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    int? Listeners,
    bool Live);

public sealed record PlayPage(string Cursor, IReadOnlyList<PluginPlay> Plays);

/// <summary>
/// Titre choisi par l'AutoDJ et pas encore à l'antenne. <paramref name="ExpectedAt"/> est l'estimation
/// d'AzuraCast.
/// </summary>
public sealed record PluginQueueItem(
    string? Title, string? Artist, DateTimeOffset ExpectedAt, int DurationSeconds, Guid? PlanItemId);

public sealed record PluginQueue(IReadOnlyList<PluginQueueItem> Items);
