using AzuraPortail.Infrastructure.Texts;

namespace AzuraPortail.Infrastructure.Notifications;

/// <summary>
/// Un genre de notification, déclaré dans les services. <paramref name="Title"/> et
/// <paramref name="Body"/> sont des modèles avec des « {nom} ». <paramref name="AlwaysImmediate"/> :
/// alerte de sécurité, jamais retenue pour le résumé quotidien.
/// </summary>
public sealed record NotificationType(string Code, string Title, string Body, bool AlwaysImmediate = false)
{
    public const string NewDevice = "security.new_device";

    public const string OtpReset = "security.otp_reset";

    public const string PlaysLost = "supervision.plays_lost";

    public const string StudioClockSkew = "supervision.studio_clock_skew";

    public const string ComponentDown = "supervision.component_down";

    public const string ComponentRecovered = "supervision.component_recovered";

    public const string SupervisionStopped = "supervision.stopped";

    public const string PlayoutUnknownMedia = "playout.unknown_media";

    public const string PreparedHeld = "prepared.held";

    public const string PreparedStopped = "prepared.stopped";

    public const string PreparedIncomplete = "prepared.incomplete";

    public const string DiskAlmostFull = "storage.disk_almost_full";

    public const string BackupFailed = "backup.failed";

    public const string BackupUnusable = "backup.unusable";

    public const string ArchiveInterrupted = "archive.interrupted";

    public const string SegmentSubmitted = "segment.submitted";

    public const string SegmentApproved = "segment.approved";

    public const string SegmentRejected = "segment.rejected";

    public const string SegmentWithdrawn = "segment.withdrawn";

    public const string SegmentInvalidated = "segment.invalidated";

    public const string SegmentExpired = "segment.expired";

    public const string SlotEmpty = "slot.empty";

    public const string RecordingMissing = "recording.missing";

    public const string RecordingReceived = "recording.received";

    public const string RecordingReplaced = "recording.replaced";

    public const string RecordingHeld = "recording.held";

    public const string RecordingWarning = "recording.warning";

    public const string RecordingStopped = "recording.stopped";

    public const string RecordingIncomplete = "recording.incomplete";

    public const string MontageAssigned = "montage.assigned";

    public const string MontageOffered = "montage.offered";

    public const string MontageDelivered = "montage.delivered";

    public const string MontageReturned = "montage.returned";

    public const string MontageAccepted = "montage.accepted";

    public const string MontageWithdrawn = "montage.withdrawn";

    public const string MontageOverdue = "montage.overdue";

    public const string AdCampaignSubmitted = "ad.campaign_submitted";

    public const string AdSpotSubmitted = "ad.spot_submitted";

    public const string AdUnreplaced = "ad.unreplaced";

    public const string AdForbiddenAiring = "ad.forbidden_airing";

    public const string PlanningAbsence = "planning.absence";

    public const string PlanningProposed = "planning.proposed";

    public const string PlanningAccepted = "planning.accepted";

    public const string PlanningDeclined = "planning.declined";

    public const string PlanningApproved = "planning.approved";

    public const string PlanningRejected = "planning.rejected";

    public const string PlanningCancelled = "planning.cancelled";

    public const string PlanningChanged = "planning.changed";

    public const string PlanningLapsed = "planning.lapsed";

    public const string PlanningReminder = "planning.reminder";

    public const string PlanningExpired = "planning.expired";

    public const string BookingConflict = "booking.conflict";

    public const string BookingCancelled = "booking.cancelled";

    public static NotificationType FromTexts(string code, bool alwaysImmediate = false) => new(
        code,
        ServerTexts.Get($"notification.{code}.title"),
        ServerTexts.Get($"notification.{code}.body"),
        alwaysImmediate);

    public static string Fill(string template, IReadOnlyDictionary<string, string> data) => data.Aggregate(
        template,
        (text, pair) => text.Replace("{" + pair.Key + "}", pair.Value, StringComparison.Ordinal));
}
