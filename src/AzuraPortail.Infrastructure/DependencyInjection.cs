using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Archive;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Billing;
using AzuraPortail.Infrastructure.Branding;
using AzuraPortail.Infrastructure.Devices;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Mail;
using AzuraPortail.Infrastructure.Maintenance;
using AzuraPortail.Infrastructure.Montage;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.OnAir;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Planning;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Plays;
using AzuraPortail.Infrastructure.Recordings;
using AzuraPortail.Infrastructure.Reports;
using AzuraPortail.Infrastructure.Rundowns;
using AzuraPortail.Infrastructure.Schedules;
using AzuraPortail.Infrastructure.Security;
using AzuraPortail.Infrastructure.Segments;
using AzuraPortail.Infrastructure.Setup;
using AzuraPortail.Infrastructure.Shows;
using AzuraPortail.Infrastructure.Statistics;
using AzuraPortail.Infrastructure.Supervision;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AzuraPortail.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "Portal";

    public static IServiceCollection AddPortalInfrastructure(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddDbContext<PortalDbContext>((provider, options) =>
        {
            var connectionString = provider.GetRequiredService<IConfiguration>()
                .GetConnectionString(ConnectionStringName)
                ?? throw new InvalidOperationException(
                    $"Chaîne de connexion '{ConnectionStringName}' absente.");
            options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();
        });

        services.TryAddSingleton(new JobOptions());
        services.AddScoped<JobQueue>();
        services.AddScoped<PeriodicJobScheduler>();
        services.AddSingleton<JobRunner>();
        services.AddJobHandler<PurgeFinishedJobs>(PurgeFinishedJobs.Type);
        services.AddSingleton(PeriodicJob.Daily(PurgeFinishedJobs.Type, PurgeFinishedJobs.Time));
        services.AddJobHandler<PurgeExpiredAccess>(PurgeExpiredAccess.Type);
        services.AddSingleton(PeriodicJob.Daily(PurgeExpiredAccess.Type, PurgeExpiredAccess.Time));
        services.AddJobHandler<PurgeAuditLog>(PurgeAuditLog.Type);
        services.AddSingleton(PeriodicJob.Daily(PurgeAuditLog.Type, PurgeAuditLog.Time));
        services.AddScoped<AuditActor>();
        services.AddScoped<AuditLog>();
        services.AddScoped<DeviceRegistry>();
        services.AddScoped<ApiKeys>();
        services.AddScoped<StudioPlan>();
        services.AddScoped<StudioRundowns>();
        services.AddScoped<StudioJournal>();
        services.AddSingleton(NotificationType.FromTexts(NotificationType.StudioClockSkew));
        services.AddSingleton<PasswordHasher>();
        services.AddScoped<OtpService>();
        services.AddScoped<TrustedDeviceService>();
        services.AddScoped<InvitationService>();
        services.AddScoped<SessionService>();
        services.AddScoped<AccountService>();
        services.AddScoped<FirstAdminService>();
        services.AddScoped<StationSettingsService>();
        services.AddScoped<InvitationMail>();
        services.AddMail();
        services.AddAzuraCast();
        services.AddPlayout();
        services.AddAudio();
        services.AddAds();
        services.AddArchive();
        services.AddScoped<ShowSheets>();
        services.AddSegments();
        services.AddMusic();
        services.AddPlanning();
        services.AddSupervision();
        services.AddSingleton<OnAirCache>();
        return services;
    }

    private static void AddSupervision(this IServiceCollection services)
    {
        foreach (var type in new[]
        {
            NotificationType.ComponentDown, NotificationType.ComponentRecovered,
            NotificationType.SupervisionStopped, NotificationType.BackupFailed, NotificationType.BackupUnusable,
        })
        {
            services.AddSingleton(NotificationType.FromTexts(type, alwaysImmediate: true));
        }

        services.AddScoped<MaintenanceService>();
        services.AddJobHandler<SupervisionWatcher>(SupervisionWatcher.Type);
        services.AddSingleton(PeriodicJob.Every(SupervisionWatcher.Type, SupervisionWatcher.Interval));
    }

    private static void AddAds(this IServiceCollection services)
    {
        services.AddSingleton(NotificationType.FromTexts(NotificationType.AdCampaignSubmitted));
        services.AddSingleton(NotificationType.FromTexts(NotificationType.AdSpotSubmitted));
        services.AddSingleton(NotificationType.FromTexts(NotificationType.AdForbiddenAiring));
        services.AddSingleton(NotificationType.FromTexts(NotificationType.AdUnreplaced));
        services.AddScoped<AdNotifications>();
        services.AddScoped<AdRuleBook>();
        services.AddScoped<AdCapacity>();
        services.AddScoped<ClosureReader>();
        services.AddScoped<AdProof>();
        services.AddScoped<AdClosures>();
        services.AddScoped<PlaceAds>();
        services.AddScoped<ManualPlacements>();
        services.AddJobHandler<PlaceAds>(PlaceAds.Type);
        services.AddSingleton(PeriodicJob.Daily(PlaceAds.Type, PlaceAds.Time));
        services.AddJobHandler<SendAdBreaks>(SendAdBreaks.Type);
        services.AddSingleton(PeriodicJob.Every(SendAdBreaks.Type, SendAdBreaks.Interval));
        services.AddJobHandler<SettleAds>(SettleAds.Type);
        services.AddSingleton(PeriodicJob.Every(SettleAds.Type, SettleAds.Interval));
    }

    private static void AddSegments(this IServiceCollection services)
    {
        services.AddScoped<ScheduleService>();
        services.AddScoped<RundownService>();
        services.AddScoped<RecordingService>();
        services.AddScoped<StudioRecordings>();
        services.AddScoped<RecordingScreens>();
        services.AddJobHandler<RecordingWatcher>(RecordingWatcher.Type);
        services.AddSingleton(PeriodicJob.Every(RecordingWatcher.Type, RecordingWatcher.Interval));
        services.AddJobHandler<SendRecordings>(SendRecordings.Type);
        services.AddSingleton(PeriodicJob.Every(SendRecordings.Type, SendRecordings.Interval));
        services.AddScoped<SegmentService>();
        services.AddScoped<MontageService>();
        foreach (var type in new[]
        {
            NotificationType.MontageAssigned, NotificationType.MontageOffered, NotificationType.MontageDelivered,
            NotificationType.MontageReturned, NotificationType.MontageAccepted, NotificationType.MontageWithdrawn,
            NotificationType.MontageOverdue,
        })
        {
            services.AddSingleton(NotificationType.FromTexts(type));
        }

        services.AddJobHandler<MontageRender>(MontageRender.Type);
        services.AddJobHandler<MontageWatcher>(MontageWatcher.Type);
        services.AddSingleton(PeriodicJob.Every(MontageWatcher.Type, MontageWatcher.Interval));
        foreach (var type in new[]
        {
            NotificationType.SegmentSubmitted, NotificationType.SegmentApproved, NotificationType.SegmentRejected,
            NotificationType.SegmentWithdrawn, NotificationType.SegmentInvalidated,
            NotificationType.SegmentExpired, NotificationType.SlotEmpty, NotificationType.RecordingMissing,
            NotificationType.RecordingHeld, NotificationType.RecordingWarning, NotificationType.RecordingStopped,
            NotificationType.RecordingIncomplete, NotificationType.RecordingReceived,
            NotificationType.RecordingReplaced,
        })
        {
            services.AddSingleton(NotificationType.FromTexts(type));
        }

        services.AddJobHandler<SlotWatcher>(SlotWatcher.Type);
        services.AddSingleton(PeriodicJob.Every(SlotWatcher.Type, SlotWatcher.Interval));
        services.AddScoped<VoiceTrackService>();
        services.AddJobHandler<SendVoiceTracks>(SendVoiceTracks.Type);
        services.AddSingleton(PeriodicJob.Every(SendVoiceTracks.Type, SendVoiceTracks.Interval));
        services.AddJobHandler<SendPreparedShows>(SendPreparedShows.Type);
        services.AddSingleton(PeriodicJob.Every(SendPreparedShows.Type, SendPreparedShows.Interval));
        services.AddSingleton(NotificationType.FromTexts(NotificationType.PreparedHeld));
        services.AddSingleton(NotificationType.FromTexts(NotificationType.PreparedStopped));
        services.AddSingleton(NotificationType.FromTexts(NotificationType.PreparedIncomplete));
        services.AddJobHandler<SendSegments>(SendSegments.Type);
        services.AddSingleton(PeriodicJob.Every(SendSegments.Type, SendSegments.Interval));
    }

    private static void AddMusic(this IServiceCollection services)
    {
        services.AddScoped<LibraryEditor>();
        services.AddScoped<CueEditor>();
        services.AddScoped<LibrarySounds>();
        services.AddJobHandler<PrepareLibrarySound>(PrepareLibrarySound.Type);
        services.AddJobHandler<LibrarySync>(LibrarySync.Type);
        services.AddSingleton(PeriodicJob.Every(LibrarySync.Type, LibrarySync.Interval));
        services.AddScoped<PlaylistEditor>();
        services.AddScoped<QuotaReport>();
        services.AddScoped<AudienceReport>();
        services.AddScoped<ListenerHistory>();
        services.AddJobHandler<ListenerStatsCollector>(ListenerStatsCollector.Type);
        services.AddSingleton(PeriodicJob.Every(ListenerStatsCollector.Type, ListenerStatsCollector.Interval));
        services.AddScoped<ShowReports>();
        services.AddJobHandler<SendShowReports>(SendShowReports.Type);
        services.AddSingleton(PeriodicJob.Every(SendShowReports.Type, SendShowReports.Interval));
        services.AddScoped<AirLogReport>();
        services.AddScoped<ClockEditor>();
        services.AddScoped<ClockPlanner>();
        services.AddScoped<PreparedShowService>();
        services.AddJobHandler<ClockPlanner>(ClockPlanner.Type);
        services.AddSingleton(PeriodicJob.Every(ClockPlanner.Type, ClockPlanner.Interval));
        services.AddJobHandler<PlaylistFeed>(PlaylistFeed.Type);
        services.AddSingleton(PeriodicJob.Every(PlaylistFeed.Type, PlaylistFeed.Interval));
    }

    private static void AddPlanning(this IServiceCollection services)
    {
        services.AddScoped<PlanningNotices>();
        services.AddScoped<PlanningService>();
        services.AddScoped<BookingService>();
        services.AddScoped<CalendarFeeds>();
        foreach (var type in new[]
        {
            NotificationType.PlanningAbsence, NotificationType.PlanningProposed, NotificationType.PlanningAccepted,
            NotificationType.PlanningDeclined, NotificationType.PlanningApproved, NotificationType.PlanningRejected,
            NotificationType.PlanningCancelled, NotificationType.PlanningChanged, NotificationType.PlanningLapsed,
            NotificationType.PlanningReminder, NotificationType.PlanningExpired,
            NotificationType.BookingConflict, NotificationType.BookingCancelled,
        })
        {
            services.AddSingleton(NotificationType.FromTexts(type));
        }

        services.AddJobHandler<PlanningWatcher>(PlanningWatcher.Type);
        services.AddSingleton(PeriodicJob.Every(PlanningWatcher.Type, PlanningWatcher.Interval));
        services.AddJobHandler<PurgePlanning>(PurgePlanning.Type);
        services.AddSingleton(PeriodicJob.Daily(PurgePlanning.Type, PurgePlanning.Time));
    }

    private static void AddAudio(this IServiceCollection services)
    {
        services.AddOptions<AudioOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            var section = configuration.GetSection(AudioOptions.Section);
            options.Path = section[nameof(AudioOptions.Path)] ?? options.Path;
            options.FFmpeg = section[nameof(AudioOptions.FFmpeg)] ?? options.FFmpeg;
            options.FFprobe = section[nameof(AudioOptions.FFprobe)] ?? options.FFprobe;
        });
        services.TryAddSingleton<AudioStorage>();
        services.AddSingleton<AudioProbe>();
        services.AddSingleton<AudioSlots>();
        services.AddScoped<AudioUploads>();
        services.AddSingleton(
            NotificationType.FromTexts(NotificationType.DiskAlmostFull, alwaysImmediate: true));
        services.AddJobHandler<AnalyzeAudio>(AnalyzeAudio.Type);
        services.AddJobHandler<CorrectAudio>(CorrectAudio.Type);
        services.AddScoped<AudioEdits>();
        services.AddJobHandler<EditAudio>(EditAudio.Type);
        services.AddJobHandler<BuildPeaks>(BuildPeaks.Type);
        services.AddJobHandler<AudioMaintenance>(AudioMaintenance.Type);
        services.AddSingleton(PeriodicJob.Daily(AudioMaintenance.Type, AudioMaintenance.Time));
    }

    private static void AddArchive(this IServiceCollection services)
    {
        services.AddOptions<ArchiveOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            var section = configuration.GetSection(ArchiveOptions.Section);
            options.Path = section[nameof(ArchiveOptions.Path)] ?? options.Path;
            options.StreamUrl = section[nameof(ArchiveOptions.StreamUrl)];
        });

        // Flux sans fin : aucun délai global. Redirection refusée, l'adresse est celle qui est réglée.
        services.AddHttpClient(ArchiveRecorder.ClientName, http =>
            {
                http.Timeout = Timeout.InfiniteTimeSpan;
                http.DefaultRequestHeaders.UserAgent.ParseAdd("AzuraPortail-Archive");
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        services.TryAddSingleton<ArchiveStorage>();
        services.AddSingleton<ArchiveRecorder>();
        services.AddScoped<ArchiveCatalog>();
        services.AddScoped<ArchiveReader>();
        services.AddScoped<ArchiveAccess>();
        services.AddSingleton(NotificationType.FromTexts(NotificationType.ArchiveInterrupted));
        services.AddJobHandler<PurgeArchive>(PurgeArchive.Type);
        services.AddSingleton(PeriodicJob.Daily(PurgeArchive.Type, PurgeArchive.Time));
    }

    private static void AddPlayout(this IServiceCollection services)
    {
        services.AddScoped<PlayoutSounds>();
        services.AddScoped<PlayoutPlan>();
        services.AddScoped<StudioAlerts>();
        services.AddSingleton(NotificationType.FromTexts(NotificationType.PlayoutUnknownMedia));
        services.AddJobHandler<PlanPusher>(PlanPusher.Type);
        services.AddSingleton(PeriodicJob.Every(PlanPusher.Type, PlanPusher.Interval));
        services.AddJobHandler<PlanSettler>(PlanSettler.Type);
        services.AddSingleton(PeriodicJob.Every(PlanSettler.Type, PlanSettler.Interval));
        services.AddScoped<StudioHandover>();
        services.AddJobHandler<StudioHandover>(StudioHandover.Type);
        services.AddSingleton(PeriodicJob.Every(StudioHandover.Type, StudioHandover.Interval));
        services.AddScoped<LiveMonitor>();
        services.AddJobHandler<LiveMonitor>(LiveMonitor.Type);
        services.AddSingleton(PeriodicJob.Every(LiveMonitor.Type, LiveMonitor.Interval));
    }

    private static void AddMail(this IServiceCollection services)
    {
        services.AddOptions<PortalOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            var section = configuration.GetSection(PortalOptions.Section);
            options.PublicUrl = Uri.TryCreate(section[nameof(PortalOptions.PublicUrl)], UriKind.Absolute, out var url)
                ? url
                : null;
            options.SecretKey = section[nameof(PortalOptions.SecretKey)];
            options.TrustedProxies = [.. section.GetSection(nameof(PortalOptions.TrustedProxies))
                .GetChildren().Select(child => child.Value!)];
        });
        services.AddOptions<MailOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            var section = configuration.GetSection(MailOptions.Section);
            options.Host = section[nameof(MailOptions.Host)];
            options.From = section[nameof(MailOptions.From)];
            options.User = section[nameof(MailOptions.User)];
            options.Password = section[nameof(MailOptions.Password)];
            if (section[nameof(MailOptions.Port)] is { Length: > 0 } port)
            {
                options.Port = int.Parse(port, System.Globalization.CultureInfo.InvariantCulture);
            }

            // Une valeur inconnue arrête tout : jamais de repli silencieux sur une connexion plus faible.
            if (section[nameof(MailOptions.Security)] is { Length: > 0 } security)
            {
                options.Security = Enum.Parse<SmtpSecurity>(security, ignoreCase: true);
            }
        });

        services.AddSingleton<SecretProtector>();
        services.AddScoped<SetupService>();
        services.AddScoped<LinkTests>();
        services.AddSingleton<IMailSender, SmtpMailSender>();
        services.AddScoped<MailQueue>();
        services.AddJobHandler<SendMail>(SendMail.Type);

        services.AddSingleton(NotificationType.FromTexts(NotificationType.NewDevice, alwaysImmediate: true));
        services.AddSingleton(NotificationType.FromTexts(NotificationType.OtpReset, alwaysImmediate: true));
        services.AddSingleton(NotificationType.FromTexts(NotificationType.PlaysLost));
        services.AddJobHandler<PlayCollector>(PlayCollector.Type);
        services.AddSingleton(PeriodicJob.Every(PlayCollector.Type, PlayCollector.Interval));
        services.AddJobHandler<ListenerSampler>(ListenerSampler.Type);
        services.AddSingleton(PeriodicJob.Every(ListenerSampler.Type, ListenerSampler.Interval));
        services.AddScoped<NotificationService>();
        services.AddScoped<DeviceService>();
        services.AddJobHandler<SendDigests>(SendDigests.Type);
        services.AddSingleton(PeriodicJob.Daily(SendDigests.Type, SendDigests.Time));
    }
}
