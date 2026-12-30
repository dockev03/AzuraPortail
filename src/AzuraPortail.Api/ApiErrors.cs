namespace AzuraPortail.Api;

/// <summary>Codes d'erreur stables, traduits côté web.</summary>
public static class ApiErrors
{
    public const string CodeKey = "code";
    public const string WorkerStopped = "worker_stopped";

    public const string DatabaseUnavailable = "database_unavailable";
    public const string NotFound = "not_found";
    public const string Unexpected = "unexpected_error";
    public const string InvalidRequest = "invalid_request";
    public const string Unauthenticated = "unauthenticated";
    public const string Forbidden = "forbidden";
    public const string OtpSetupRequired = "otp_setup_required";
    public const string OtpRequired = "otp_required";
    public const string OtpCodeRequired = "otp_code_required";
    public const string OtpInvalid = "otp_invalid";
    public const string OtpBlocked = "otp_blocked";
    public const string OtpNotActive = "otp_not_active";
    public const string OtpMandatory = "otp_mandatory";
    public const string OtpSelfReset = "otp_self_reset";
    public const string CsrfFailed = "csrf_failed";
    public const string TooManyAttempts = "too_many_attempts";
    public const string InvalidCredentials = "invalid_credentials";
    public const string InvitationInvalid = "invitation_invalid";
    public const string PasswordRejected = "password_rejected";
    public const string EmailTaken = "email_taken";
    public const string InvalidRoles = "invalid_roles";
    public const string LastAdmin = "last_admin";
    public const string AccountDisabled = "account_disabled";
    public const string PairingInvalid = "pairing_invalid";
    public const string EventConflict = "event_conflict";
    public const string ClockSkew = "clock_skew";

    public const string InvalidImage = "invalid_image";
    public const string ImageTooLarge = "image_too_large";
    public const string InvalidTimeZone = "invalid_time_zone";
    public const string InvalidTheme = "invalid_theme";
    public const string InvalidPicture = "invalid_picture";
    public const string ShowInactive = "show_inactive";
    public const string AudioTooLarge = "audio_too_large";
    public const string StorageFull = "storage_full";
    public const string UploadOffset = "upload_offset";
    public const string UploadCorrupted = "upload_corrupted";

    /// <summary>Le fichier entier n'est pas celui que le studio a déclaré : à renvoyer depuis le début.</summary>
    public const string UploadMismatch = "upload_mismatch";
    public const string SlotTaken = "slot_taken";
    public const string UploadIncomplete = "upload_incomplete";
    public const string AudioEditInvalid = "audio_edit_invalid";
    public const string AudioEditRunning = "audio_edit_running";
    public const string AudioNotReady = "audio_not_ready";
    public const string ArchiveGap = "archive_gap";
    public const string AdvertiserInUse = "advertiser_in_use";
    public const string CampaignChanged = "campaign_changed";
    public const string CampaignState = "campaign_state";
    public const string CampaignEnded = "campaign_ended";
    public const string AdSelfApproval = "ad_self_approval";
    public const string SpotSoundNotReady = "spot_sound_not_ready";
    public const string AdBreakFrozen = "ad_break_frozen";

    // Refus d'un spot à la main : « placement_ » suivi du motif (PlacementReason).
    public const string PlacementJingle = "placement_jingle";
    public const string PlacementOverlap = "placement_overlap";
    public const string PlacementWindow = "placement_window";
    public const string PlacementSector = "placement_sector";
    public const string PlacementNoSpot = "placement_no_spot";
    public const string PlacementTooLong = "placement_too_long";
    public const string PlacementUsed = "placement_used";
    public const string PlacementAdvertiser = "placement_advertiser";
    public const string PlacementCompetitor = "placement_competitor";
    public const string PlacementFull = "placement_full";
    public const string PlacementCampaign = "placement_campaign";
    public const string PlacementQuota = "placement_quota";

    public static string DefaultCode(int? status) => status switch
    {
        StatusCodes.Status400BadRequest or StatusCodes.Status415UnsupportedMediaType => InvalidRequest,
        StatusCodes.Status401Unauthorized => Unauthenticated,
        StatusCodes.Status403Forbidden => Forbidden,
        StatusCodes.Status404NotFound => NotFound,
        _ => Unexpected,
    };

    public static IResult Problem(int status, string code) => Results.Problem(
        statusCode: status,
        extensions: new Dictionary<string, object?> { [CodeKey] = code });
}
