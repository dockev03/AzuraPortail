namespace AzuraPortail.Core.Audit;

/// <summary>
/// Une ligne du journal des actions. Ajout seulement : ni modification, ni corbeille, d'où l'absence
/// d'héritage de <see cref="Entity"/>. La base refuse aussi ces écritures.
/// </summary>
public sealed class AuditEntry
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public required Guid StationId { get; init; }

    public required DateTimeOffset At { get; init; }

    /// <summary>Nul : commande lancée sur le serveur.</summary>
    public Guid? ActorId { get; init; }

    /// <summary>Nom au moment de l'action.</summary>
    public string? ActorName { get; init; }

    public required string Action { get; init; }

    public required string ObjectType { get; init; }

    public Guid? ObjectId { get; init; }

    public required string ObjectLabel { get; init; }

    /// <summary>JSON. Jamais de secret : voir les vues dédiées de chaque action.</summary>
    public string? Before { get; init; }

    public string? After { get; init; }
}

/// <summary>Codes stables des actions journalisées.</summary>
public static class AuditActions
{
    public const string AccountInvited = "account.invited";
    public const string AccountUpdated = "account.updated";
    public const string AccountRolesChanged = "account.roles_changed";
    public const string AccountDeleted = "account.deleted";
    public const string AccountLinkRenewed = "account.link_renewed";
    public const string AccountSessionsRevoked = "account.sessions_revoked";
    public const string AccountPasswordSet = "account.password_set";
    public const string OtpEnabled = "account.otp_enabled";
    public const string OtpDisabled = "account.otp_disabled";
    public const string OtpReset = "account.otp_reset";
    public const string RecoveryCodesRenewed = "account.recovery_codes_renewed";
    public const string RecoveryCodeUsed = "account.recovery_code_used";
    public const string FirstAdminLink = "account.admin_created";
    public const string StationCreated = "station.created";
    public const string StationUpdated = "station.updated";
    public const string StationThemeChanged = "station.theme_changed";
    public const string StationLogoChanged = "station.logo_changed";
    public const string StationLogoRemoved = "station.logo_removed";
    public const string StationLoudnessChanged = "station.loudness_changed";
    public const string ShowCreated = "show.created";
    public const string ShowUpdated = "show.updated";
    public const string AudioUploaded = "audio.uploaded";
    public const string AudioDeleted = "audio.deleted";
    public const string RecordingCreated = "recording.created";
    public const string RecordingUpdated = "recording.updated";
    public const string RecordingDeleted = "recording.deleted";
    public const string AudioVersionChosen = "audio.version_chosen";
    public const string AudioEdited = "audio.edited";
    public const string MontageRequested = "montage.requested";
    public const string MontageUpdated = "montage.updated";
    public const string MontageTaken = "montage.taken";
    public const string MontageReleased = "montage.released";
    public const string MontageSourceDownloaded = "montage.source_downloaded";
    public const string MontageDelivered = "montage.delivered";
    public const string MontageReturned = "montage.returned";
    public const string MontageAccepted = "montage.accepted";
    public const string MontageCancelled = "montage.cancelled";
    public const string ShowPolicyChanged = "show.policy_changed";
    public const string SlotCreated = "slot.created";
    public const string SlotRemoved = "slot.removed";
    public const string SegmentSubmitted = "segment.submitted";
    public const string SegmentUpdated = "segment.updated";
    public const string SegmentApproved = "segment.approved";
    public const string SegmentRejected = "segment.rejected";
    public const string SegmentWithdrawn = "segment.withdrawn";
    public const string SegmentInvalidated = "segment.invalidated";
    public const string SegmentExpired = "segment.expired";
    public const string VoiceTrackScheduled = "voice_track.scheduled";
    public const string VoiceTrackCancelled = "voice_track.cancelled";
    public const string PreparedShowCreated = "prepared_show.created";
    public const string PreparedShowUpdated = "prepared_show.updated";
    public const string PreparedShowDeleted = "prepared_show.deleted";
    public const string AudioExpiryChanged = "audio.expiry_changed";
    public const string SlotFallbackChanged = "slot.fallback_changed";
    public const string StationSlotAlertChanged = "station.slot_alert_changed";
    public const string StationAdThresholdChanged = "station.ad_threshold_changed";
    public const string StationArchiveChanged = "station.archive_changed";
    public const string StationDataRestored = "station.data_restored";
    public const string SetupProgressChanged = "setup.progress_changed";
    public const string SetupLinkTested = "setup.link_tested";
    public const string ArchiveExtracted = "archive.extracted";

    /// <summary>Écoute par un appareil du studio.</summary>
    public const string ArchiveListened = "archive.listened";
    public const string SchedulePublished = "schedule.published";
    public const string ScheduleRestored = "schedule.restored";
    public const string ScheduleDraftDiscarded = "schedule.draft_discarded";
    public const string DeviceCreated = "device.created";
    public const string DevicePaired = "device.paired";
    public const string DeviceRevoked = "device.revoked";
    public const string AdvertiserCreated = "advertiser.created";
    public const string AdvertiserUpdated = "advertiser.updated";
    public const string AdvertiserDeleted = "advertiser.deleted";
    public const string CampaignCreated = "campaign.created";
    public const string CampaignUpdated = "campaign.updated";
    public const string CampaignApproved = "campaign.approved";
    public const string CampaignPaused = "campaign.paused";
    public const string CampaignResumed = "campaign.resumed";
    public const string CampaignCancelled = "campaign.cancelled";
    public const string CampaignDeleted = "campaign.deleted";
    public const string CampaignClosed = "campaign.closed";
    public const string CampaignAdjusted = "campaign.adjusted";
    public const string ApiKeyCreated = "api_key.created";
    public const string ApiKeyRevoked = "api_key.revoked";
    public const string SpotAdded = "spot.added";
    public const string SpotUpdated = "spot.updated";
    public const string SpotApproved = "spot.approved";
    public const string SpotRejected = "spot.rejected";
    public const string SpotRemoved = "spot.removed";
    public const string AdBreakCreated = "ad_break.created";
    public const string AdBreakUpdated = "ad_break.updated";
    public const string AdBreakDeleted = "ad_break.deleted";
    public const string AdSpotPlaced = "ad_break.spot_placed";
    public const string AdSpotExcluded = "ad_break.spot_excluded";
    public const string AdRuleUpdated = "ad_rule.updated";
    public const string AdRuleConfirmed = "ad_rule.confirmed";

    public const string AbsenceAdded = "absence.added";
    public const string AbsenceRemoved = "absence.removed";
    public const string ReplacementProposed = "replacement.proposed";
    public const string ReplacementAccepted = "replacement.accepted";
    public const string ReplacementDeclined = "replacement.declined";
    public const string ReplacementApproved = "replacement.approved";
    public const string ReplacementRejected = "replacement.rejected";
    public const string ReplacementCancelled = "replacement.cancelled";
    public const string BookingCreated = "studio_booking.created";
    public const string BookingCancelled = "studio_booking.cancelled";
    public const string CalendarFeedIssued = "calendar_feed.issued";
    public const string CalendarFeedRevoked = "calendar_feed.revoked";

    public const string ClockCreated = "clock.created";
    public const string ClockUpdated = "clock.updated";
    public const string ClockDeleted = "clock.deleted";
    public const string ClockHourRegenerated = "clock_hour.regenerated";
    public const string ClockPickPinned = "clock_pick.pinned";
    public const string ClockPickReleased = "clock_pick.released";
    public const string MusicCategoryCreated = "music_category.created";
    public const string MusicCategoryRenamed = "music_category.renamed";
    public const string MusicCategoryQuotaChanged = "music_category.quota_changed";
    public const string MusicCategoryRestChanged = "music_category.rest_changed";
    public const string MusicCategoryDeleted = "music_category.deleted";
    public const string PlaylistCreated = "playlist.created";
    public const string PlaylistUpdated = "playlist.updated";
    public const string PlaylistAttached = "playlist.attached";
    public const string PlaylistDetached = "playlist.detached";
    public const string PlaylistFeedChanged = "playlist.feed_changed";
    public const string PlaylistRemoved = "playlist.removed";
    public const string QuotaSlotCreated = "quota_slot.created";
    public const string QuotaSlotUpdated = "quota_slot.updated";
    public const string QuotaSlotDeleted = "quota_slot.deleted";
    public const string RotationRuleUpdated = "rotation_rule.updated";
    public const string TrackUpdated = "track.updated";
    public const string TrackReattached = "track.reattached";
    public const string TrackFileReplaced = "track.file_replaced";
    public const string TrackRestored = "track.restored";
    public const string TrackRetired = "track.retired";
    public const string TrackCuesChanged = "track.cues_changed";
    public const string TrackForbiddenChanged = "track.forbidden_changed";
    public const string AirlogFormatCreated = "airlog_format.created";
    public const string AirlogFormatUpdated = "airlog_format.updated";
    public const string AirlogFormatDeleted = "airlog_format.deleted";

    public static readonly IReadOnlyList<string> All =
    [
        AbsenceAdded, AbsenceRemoved, ReplacementProposed, ReplacementAccepted, ReplacementDeclined,
        ReplacementApproved, ReplacementRejected, ReplacementCancelled, BookingCreated, BookingCancelled,
        CalendarFeedIssued, CalendarFeedRevoked,
        MontageRequested, MontageUpdated, MontageTaken, MontageReleased, MontageSourceDownloaded,
        MontageDelivered, MontageReturned, MontageAccepted, MontageCancelled,
        AccountInvited, AccountUpdated, AccountRolesChanged, AccountDeleted, AccountLinkRenewed,
        AccountSessionsRevoked, AccountPasswordSet, OtpEnabled, OtpDisabled, OtpReset,
        RecoveryCodesRenewed, RecoveryCodeUsed, FirstAdminLink, StationCreated, SetupProgressChanged, SetupLinkTested, ShowCreated, ShowUpdated,
        StationUpdated, StationThemeChanged, StationLogoChanged, StationLogoRemoved,
        DeviceCreated, DevicePaired, DeviceRevoked, AudioUploaded, AudioDeleted, RecordingCreated, RecordingUpdated, RecordingDeleted,
        AudioVersionChosen, AudioEdited, StationLoudnessChanged, ShowPolicyChanged, SlotCreated, SlotRemoved,
        SegmentSubmitted, SegmentUpdated, SegmentApproved, SegmentRejected, SegmentWithdrawn, SegmentInvalidated,
        SegmentExpired, VoiceTrackScheduled, VoiceTrackCancelled, PreparedShowCreated, PreparedShowUpdated,
        PreparedShowDeleted, AudioExpiryChanged, SlotFallbackChanged, StationSlotAlertChanged,
        StationAdThresholdChanged, StationArchiveChanged, StationDataRestored, ArchiveExtracted, ArchiveListened,
        SchedulePublished, ScheduleRestored, ScheduleDraftDiscarded,
        AdvertiserCreated, AdvertiserUpdated, AdvertiserDeleted, CampaignCreated, CampaignUpdated, CampaignApproved,
        CampaignPaused, CampaignResumed, CampaignCancelled, CampaignDeleted, SpotAdded, SpotUpdated, SpotApproved,
        SpotRejected, SpotRemoved, AdBreakCreated, AdBreakUpdated, AdBreakDeleted, AdSpotPlaced, AdSpotExcluded,
        AdRuleUpdated, AdRuleConfirmed, CampaignClosed, CampaignAdjusted, ApiKeyCreated, ApiKeyRevoked,
        ClockCreated, ClockUpdated, ClockDeleted, ClockHourRegenerated, ClockPickPinned, ClockPickReleased,
        MusicCategoryCreated, MusicCategoryRenamed, MusicCategoryQuotaChanged, MusicCategoryRestChanged,
        MusicCategoryDeleted, PlaylistCreated, PlaylistUpdated, PlaylistAttached, PlaylistDetached,
        PlaylistFeedChanged, PlaylistRemoved, QuotaSlotCreated, QuotaSlotUpdated, QuotaSlotDeleted,
        RotationRuleUpdated, TrackUpdated, TrackReattached, TrackFileReplaced, TrackRestored, TrackRetired,
        TrackCuesChanged, TrackForbiddenChanged,
        AirlogFormatCreated, AirlogFormatUpdated, AirlogFormatDeleted,
    ];
}
