using System.Text.Json.Serialization;
using AzuraPortail.Core.Playout;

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

    [JsonStringEnumMemberName("show")]
    Show,
}

[JsonConverter(typeof(JsonStringEnumConverter<PlanItemMode>))]
public enum PlanItemMode
{
    [JsonStringEnumMemberName("soft")]
    Soft,

    [JsonStringEnumMemberName("strict")]
    Strict,
}

/// <param name="Mix">
/// Calage d'un enchaînement à superposer (VT-05). Absent sinon : un plugin d'avant la 0.10.0 l'ignore et joue les
/// trois sons à la suite.
/// </param>
/// <param name="Voices">Émission préparée seulement : ses voix. Les autres sons sont des titres.</param>
/// <param name="Breaks">
/// Émission enregistrée seulement, même vide : ses sons sont des parties jouées en entier, et rien d'autre de souple
/// ne passe entre elles.
/// </param>
public sealed record PlanItem(
    Guid Id,
    PlanItemKind Kind,
    DateTimeOffset DueAt,
    DateTimeOffset WindowEnd,
    PlanItemMode Mode,
    int Priority,
    IReadOnlyList<string> Media,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoiceMix? Mix = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PlanVoice>? Voices = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PlanBreak>? Breaks = null);

/// <summary>Écran ou chronique à passer à une coupure d'une émission enregistrée (PAD-04).</summary>
/// <param name="After">Rang de la partie, à partir de 0. -1 : avant la première.</param>
public sealed record PlanBreak(int After, Guid ItemId, DateTimeOffset NotBefore);

/// <summary>Voix d'une émission préparée (VT-08), entre deux titres.</summary>
/// <param name="Mix">Nul : à la suite.</param>
public sealed record PlanVoice(int Position, VoiceMix? Mix);

public sealed record BroadcastPlan(
    int Version,
    long Revision,
    DateTimeOffset From,
    DateTimeOffset To,
    IReadOnlyList<PlanItem> Items);

/// <summary>Réglages des statistiques d'AzuraCast.</summary>
/// <param name="Level"><c>all</c>, sinon les écoutes sont effacées.</param>
/// <param name="KeepDays">0 : sans limite.</param>
public sealed record PluginAudienceSettings(string Level, int KeepDays)
{
    public const string All = "all";
}

/// <param name="AutoCue">AutoCue actif sur la station. Nul : plugin d'avant la 0.7.0.</param>
/// <param name="Audience">Nul : plugin d'avant la 0.8.0.</param>
/// <param name="Shows">Émissions préparées, de la veille au lendemain. Nul : plugin d'avant la 0.11.0.</param>
public sealed record PluginHealth(
    string PluginVersion,
    string AzuracastVersion,
    long PlanRevision,
    IReadOnlyList<string> Capabilities,
    bool? AutoCue = null,
    PluginAudienceSettings? Audience = null,
    IReadOnlyList<PluginShow>? Shows = null);

/// <param name="State">Voir <see cref="Core.Music.PreparedAirState"/>.</param>
public sealed record PluginShow(Guid ItemId, string State);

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

public sealed record AudienceWindow(DateTimeOffset From, DateTimeOffset To);

public sealed record AudienceRequest(IReadOnlyList<AudienceWindow> Windows);

public sealed record PluginAudienceTotals(int Listeners, int Connections, long Seconds);

/// <param name="Value">Vide : inconnu d'AzuraCast.</param>
public sealed record PluginAudienceLine(
    string Dimension, string? Country, string? Region, string Value, int Listeners, int Connections, long Seconds);

/// <summary>Totaux calculés dans AzuraCast (PIL-06) : aucune adresse IP n'en sort.</summary>
/// <param name="Since">Plus ancienne écoute encore gardée.</param>
public sealed record PluginAudience(
    int KeepDays,
    DateTimeOffset? Since,
    PluginAudienceTotals Totals,
    PluginAudienceTotals Bots,
    IReadOnlyList<PluginAudienceLine> Breakdown);
