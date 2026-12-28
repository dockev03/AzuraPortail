using AzuraPortail.Core.Playout;

namespace AzuraPortail.Core.Segments;

/// <summary>Codes d'erreur stables des chroniques.</summary>
public static class SegmentErrors
{
    public const string NotFound = "not_found";
    public const string Forbidden = "forbidden";
    public const string Invalid = "invalid_request";
    public const string ShowInactive = "show_inactive";
    public const string SoundNotReady = "segment_sound_not_ready";
    public const string Past = "segment_past";
    public const string Conflict = "segment_conflict";
    public const string StrictForbidden = "segment_strict_forbidden";
    public const string SelfApproval = "segment_self_approval";
    public const string Changed = "segment_changed";
    public const string Closed = "segment_closed";
    public const string ReasonRequired = "segment_reason_required";
    public const string SameSound = "segment_same_sound";
    public const string SoundExpired = "segment_sound_expired";
}

/// <summary>Un passage déjà prévu, pour chercher les conflits.</summary>
public sealed record BusyTime(string? Label, DateTimeOffset Start, TimeSpan Duration, Guid? ShowId = null)
{
    public DateTimeOffset End => Start + Duration;
}

public static class SegmentRules
{
    public const int DefaultToleranceMinutes = 15;
    public const int MaxToleranceMinutes = 240;
    public const int MaxIntroLength = 2000;
    public const int MaxReasonLength = 500;

    /// <summary>Écart maximal proposé autour de l'heure demandée.</summary>
    private static readonly TimeSpan _searchRange = TimeSpan.FromHours(3);

    public const int DefaultAlertMinutes = 60;
    public const int MinAlertMinutes = 5;
    public const int MaxAlertMinutes = 1440;
    public const int MaxValidityHours = 8760;

    /// <summary>Dernier départ possible : jamais après l'expiration du son (CHR-04).</summary>
    public static DateTimeOffset LastStart(DateTimeOffset windowEnd, DateTimeOffset? expiresAt) =>
        expiresAt < windowEnd ? expiresAt.Value : windowEnd;

    /// <summary>Périmé à l'heure prévue. En heure stricte, le plugin a besoin d'une minute pour le lancer.</summary>
    public static bool IsExpiredFor(DateTimeOffset dueAt, string mode, DateTimeOffset? expiresAt) =>
        expiresAt is { } end && (mode == PlayoutMode.Strict
            ? end - dueAt < PlayoutRules.MinStrictWindow
            : end <= dueAt);

    /// <summary>
    /// Créneau vide : les auteurs sont prévenus au délai réglé, les responsables à la moitié de ce délai. Rien
    /// après l'heure prévue.
    /// </summary>
    public static (bool Authors, bool Managers) AlertsDue(DateTimeOffset dueAt, TimeSpan lead, DateTimeOffset now) =>
        now >= dueAt ? (false, false) : (now >= dueAt - lead, now >= dueAt - (lead / 2));

    /// <summary>L'exception de la personne l'emporte sur le réglage de l'émission.</summary>
    public static string ReviewModeFor(string showMode, ShowMemberPolicy? policy) => policy?.ReviewMode ?? showMode;

    public static IReadOnlyList<BusyTime> Conflicts(
        IEnumerable<BusyTime> busy, DateTimeOffset start, TimeSpan duration) =>
        [.. busy.Where(other => start < other.End && other.Start < start + duration).OrderBy(other => other.Start)];

    /// <summary>
    /// Heures libres les plus proches, à venir : juste après un passage prévu, ou juste avant. Arrondies à la
    /// minute, puisqu'un passage se place à la minute.
    /// </summary>
    public static IReadOnlyList<DateTimeOffset> FreeTimes(
        IReadOnlyCollection<BusyTime> busy,
        DateTimeOffset wanted,
        TimeSpan duration,
        DateTimeOffset now,
        int count = 3) =>
        [.. busy
            .SelectMany(other => new[] { RoundUp(other.End), RoundDown(other.Start - duration) })
            .Where(time => time > now && (time - wanted).Duration() <= _searchRange
                && Conflicts(busy, time, duration).Count == 0)
            .Distinct()
            .OrderBy(time => (time - wanted).Duration())
            .ThenBy(time => time)
            .Take(count)];

    private static DateTimeOffset RoundDown(DateTimeOffset time) =>
        new(time.UtcTicks - (time.UtcTicks % TimeSpan.TicksPerMinute), TimeSpan.Zero);

    private static DateTimeOffset RoundUp(DateTimeOffset time) =>
        RoundDown(time + TimeSpan.FromTicks(TimeSpan.TicksPerMinute - 1));
}
