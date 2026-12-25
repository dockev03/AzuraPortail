namespace AzuraPortail.Core.Ads;

/// <summary>Codes d'erreur stables de la publicité.</summary>
public static class AdErrors
{
    public const string Invalid = "invalid_request";
    public const string NotFound = "not_found";
    public const string AdvertiserInUse = "advertiser_in_use";
    public const string CampaignChanged = "campaign_changed";
    public const string CampaignState = "campaign_state";
    public const string CampaignEnded = "campaign_ended";
    public const string CampaignNotFinal = "campaign_not_final";
    public const string SelfApproval = "ad_self_approval";
    public const string SoundNotReady = "spot_sound_not_ready";
    public const string MentionRequired = "spot_mention_required";
    public const string AdBreakOverlap = "ad_break_overlap";
    public const string AdBreakJingle = "ad_break_jingle";
    public const string JingleInUse = "jingle_in_use";
}

public static class CampaignRules
{
    public const int MaxNameLength = 200;
    public const int MaxContactLength = 500;
    public const int MaxExternalRefLength = 100;
    public const int MaxReasonLength = 500;
    public const int MaxAirings = 100_000;
    public const int MaxPriority = 5;
    public const int MaxWeight = 100;
    public const int MaxWindows = 20;
    public const int MaxDays = 3 * 366;

    private const int EveryDay = 0b111_1111;

    public static bool IsValidPeriod(DateOnly start, DateOnly end) =>
        end >= start && end.DayNumber - start.DayNumber < MaxDays;

    public static bool IsValidWindow(int days, TimeOnly start, TimeOnly end, int weight) =>
        days is > 0 and <= EveryDay
        && (end == TimeOnly.MinValue || start < end)
        && weight is >= 1 and <= MaxWeight
        && start.Ticks % TimeSpan.TicksPerMinute == 0
        && end.Ticks % TimeSpan.TicksPerMinute == 0;

    /// <summary>
    /// Statut montré. <paramref name="today"/> : la date à la station, jamais celle du serveur.
    /// </summary>
    public static string PhaseOf(string status, DateOnly start, DateOnly end, DateOnly today) => status switch
    {
        CampaignStatus.Cancelled or CampaignStatus.Closed => status,
        CampaignStatus.Approved or CampaignStatus.Paused when today > end => CampaignStatus.Ended,
        CampaignStatus.Approved when today >= start => CampaignStatus.Running,
        _ => status,
    };
}
