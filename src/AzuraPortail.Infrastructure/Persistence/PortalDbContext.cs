using System.Text.Json;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Billing;
using AzuraPortail.Core.Devices;
using AzuraPortail.Core.Montage;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Notifications;
using AzuraPortail.Core.Planning;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Core.Reports;
using AzuraPortail.Core.Rundowns;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Setup;
using AzuraPortail.Core.Statistics;
using AzuraPortail.Core.Supervision;
using AzuraPortail.Infrastructure.Ads;
using AzuraPortail.Infrastructure.Devices;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace AzuraPortail.Infrastructure.Persistence;

public sealed class PortalDbContext(DbContextOptions<PortalDbContext> options, TimeProvider timeProvider)
    : DbContext(options)
{
    public DbSet<Station> Stations => Set<Station>();

    public DbSet<StationAsset> StationAssets => Set<StationAsset>();

    public DbSet<Job> Jobs => Set<Job>();

    public DbSet<Show> Shows => Set<Show>();

    public DbSet<ShowImage> ShowImages => Set<ShowImage>();

    public DbSet<AudioAsset> AudioAssets => Set<AudioAsset>();

    public DbSet<AudioVersion> AudioVersions => Set<AudioVersion>();

    public DbSet<AudioUpload> AudioUploads => Set<AudioUpload>();

    public DbSet<MontageTask> MontageTasks => Set<MontageTask>();

    public DbSet<MontageComment> MontageComments => Set<MontageComment>();

    public DbSet<Segment> Segments => Set<Segment>();

    public DbSet<SegmentSlot> SegmentSlots => Set<SegmentSlot>();

    public DbSet<SlotOccurrence> SlotOccurrences => Set<SlotOccurrence>();

    public DbSet<ShowMemberPolicy> ShowMemberPolicies => Set<ShowMemberPolicy>();

    public DbSet<ScheduleVersion> ScheduleVersions => Set<ScheduleVersion>();

    public DbSet<Rundown> Rundowns => Set<Rundown>();

    public DbSet<Availability> Availabilities => Set<Availability>();

    public DbSet<Absence> Absences => Set<Absence>();

    public DbSet<Replacement> Replacements => Set<Replacement>();

    public DbSet<StudioBooking> StudioBookings => Set<StudioBooking>();

    public DbSet<CalendarFeed> CalendarFeeds => Set<CalendarFeed>();

    public DbSet<RundownItem> RundownItems => Set<RundownItem>();

    public DbSet<AppUser> Users => Set<AppUser>();

    public DbSet<RoleGrant> RoleGrants => Set<RoleGrant>();

    public DbSet<UserSession> Sessions => Set<UserSession>();

    public DbSet<UserInvitation> Invitations => Set<UserInvitation>();

    public DbSet<UserOtp> UserOtps => Set<UserOtp>();

    public DbSet<RecoveryCode> RecoveryCodes => Set<RecoveryCode>();

    public DbSet<TrustedDevice> TrustedDevices => Set<TrustedDevice>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<KnownDevice> KnownDevices => Set<KnownDevice>();

    public DbSet<Device> Devices => Set<Device>();

    public DbSet<ComponentState> ComponentStates => Set<ComponentState>();

    public DbSet<EncoderState> EncoderStates => Set<EncoderState>();

    public DbSet<Play> Plays => Set<Play>();

    public DbSet<PlayCursor> PlayCursors => Set<PlayCursor>();

    public DbSet<ListenerSample> ListenerSamples => Set<ListenerSample>();

    public DbSet<ListenerStatPeriod> ListenerStatPeriods => Set<ListenerStatPeriod>();

    public DbSet<PlayGap> PlayGaps => Set<PlayGap>();

    public DbSet<PlayoutItem> PlayoutItems => Set<PlayoutItem>();

    public DbSet<VoiceTrack> VoiceTracks => Set<VoiceTrack>();

    public DbSet<PlayoutItemMedia> PlayoutItemMedia => Set<PlayoutItemMedia>();

    public DbSet<PlayoutState> PlayoutStates => Set<PlayoutState>();

    public DbSet<LiveSession> LiveSessions => Set<LiveSession>();

    public DbSet<LiveSignal> LiveSignals => Set<LiveSignal>();

    public DbSet<StudioAlert> StudioAlerts => Set<StudioAlert>();

    public DbSet<AirEvent> AirEvents => Set<AirEvent>();

    public DbSet<StudioSpan> StudioSpans => Set<StudioSpan>();

    public DbSet<ShowReport> ShowReports => Set<ShowReport>();

    public DbSet<ArchiveHour> ArchiveHours => Set<ArchiveHour>();

    public DbSet<ArchiveGap> ArchiveGaps => Set<ArchiveGap>();

    public DbSet<Advertiser> Advertisers => Set<Advertiser>();

    public DbSet<Campaign> Campaigns => Set<Campaign>();

    public DbSet<CampaignWindow> CampaignWindows => Set<CampaignWindow>();

    public DbSet<Spot> Spots => Set<Spot>();

    public DbSet<AdBreakTemplate> AdBreakTemplates => Set<AdBreakTemplate>();

    public DbSet<AdBreak> AdBreaks => Set<AdBreak>();

    public DbSet<AdPlacement> AdPlacements => Set<AdPlacement>();

    public DbSet<AdShortfall> AdShortfalls => Set<AdShortfall>();

    public DbSet<AdSectorRule> AdSectorRules => Set<AdSectorRule>();

    public DbSet<AdForbiddenWindow> AdForbiddenWindows => Set<AdForbiddenWindow>();

    public DbSet<CampaignClosure> CampaignClosures => Set<CampaignClosure>();

    public DbSet<CampaignAdjustment> CampaignAdjustments => Set<CampaignAdjustment>();

    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();

    public DbSet<Track> Tracks => Set<Track>();

    public DbSet<TrackMedia> TrackMedia => Set<TrackMedia>();

    public DbSet<MusicCategory> MusicCategories => Set<MusicCategory>();

    public DbSet<Playlist> Playlists => Set<Playlist>();

    public DbSet<QuotaSlot> QuotaSlots => Set<QuotaSlot>();

    public DbSet<AirLogFormat> AirLogFormats => Set<AirLogFormat>();

    public DbSet<RotationRule> RotationRules => Set<RotationRule>();

    public DbSet<TrackForbiddenWindow> TrackForbiddenWindows => Set<TrackForbiddenWindow>();

    public DbSet<MusicClock> MusicClocks => Set<MusicClock>();

    public DbSet<ClockHour> ClockHours => Set<ClockHour>();

    public DbSet<ClockPick> ClockPicks => Set<ClockPick>();

    public DbSet<PreparedShow> PreparedShows => Set<PreparedShow>();

    public DbSet<PreparedItem> PreparedItems => Set<PreparedItem>();

    public DbSet<LibraryState> LibraryStates => Set<LibraryState>();

    public DbSet<Recording> Recordings => Set<Recording>();

    public DbSet<RecordingPart> RecordingParts => Set<RecordingPart>();

    public DbSet<RecordingTrack> RecordingTracks => Set<RecordingTrack>();

    public DbSet<RecordingAlert> RecordingAlerts => Set<RecordingAlert>();

    public DbSet<DeclaredTrack> DeclaredTracks => Set<DeclaredTrack>();

    /// <summary>La station de l'installation (ADR-9), ou null avant sa création.</summary>
    public Task<Guid?> FirstStationIdAsync(CancellationToken cancellationToken) =>
        Stations.OrderBy(s => s.CreatedAt).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(cancellationToken);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RequestPlacement();
        StampEntities();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        RequestPlacement();
        StampEntities();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Station>(station =>
        {
            station.ToTable("station");
            station.Property(s => s.Name).HasMaxLength(200);
            station.Property(s => s.Slogan).HasMaxLength(300);
            station.Property(s => s.TimeZone).HasMaxLength(64);
            station.Property(s => s.Language).HasMaxLength(16);
            station.Property(s => s.Theme).HasColumnType("jsonb");
            station.Property(s => s.TargetLufs)
                .HasDefaultValue(LoudnessTarget.DefaultLufs).HasSentinel(LoudnessTarget.DefaultLufs);
            station.Property(s => s.TargetPeakDb)
                .HasDefaultValue(LoudnessTarget.DefaultPeakDb).HasSentinel(LoudnessTarget.DefaultPeakDb);
            station.Ignore(s => s.Loudness);
            station.Property(s => s.SetupDone).HasDefaultValue(SetupStep.None);
            station.Property(s => s.SetupDismissed).HasDefaultValue(false);
            station.Property(s => s.EmptySlotAlertMinutes)
                .HasDefaultValue(SegmentRules.DefaultAlertMinutes).HasSentinel(SegmentRules.DefaultAlertMinutes);
            station.Property(s => s.AdMinAiredPercent)
                .HasDefaultValue(AdAiring.DefaultMinPercent).HasSentinel(AdAiring.DefaultMinPercent);
            station.Property(s => s.ArchiveRetentionDays)
                .HasDefaultValue(ArchiveRules.DefaultRetentionDays).HasSentinel(ArchiveRules.DefaultRetentionDays);
            station.HasQueryFilter(s => s.DeletedAt == null);
        });

        ConfigureStationAssets(modelBuilder);
        ConfigureAds(modelBuilder);
        ConfigureArchive(modelBuilder);
        ConfigurePlanning(modelBuilder);

        modelBuilder.Entity<Job>(job =>
        {
            job.ToTable("job", table => table.HasCheckConstraint(
                "ck_job_status", "status IN ('pending', 'running', 'done', 'failed')"));
            job.Property(j => j.Type).HasMaxLength(100);
            job.Property(j => j.Payload).HasColumnType("jsonb");
            job.Property(j => j.Status).HasMaxLength(16);
            job.Property(j => j.DedupKey).HasMaxLength(200);
            job.HasOne<Station>().WithMany().HasForeignKey(j => j.StationId).OnDelete(DeleteBehavior.Restrict);
            job.HasIndex(j => j.DedupKey).IsUnique();
            job.HasIndex(j => j.RunAt).HasFilter("status IN ('pending', 'running')");
        });

        modelBuilder.Entity<Show>(show =>
        {
            show.ToTable("show", table => table.HasCheckConstraint("ck_show_kind", "kind IN ('program', 'segment')"));
            show.Property(s => s.Name).HasMaxLength(200);
            show.Property(s => s.Kind).HasMaxLength(16).HasDefaultValue(ShowKind.Program);
            show.Property(s => s.IsActive).HasDefaultValue(true).HasSentinel(true);
            show.Property(s => s.Description).HasMaxLength(2000);
            show.Property(s => s.ReviewMode).HasMaxLength(16).HasDefaultValue(ReviewMode.Review);
            show.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            show.HasQueryFilter(s => s.DeletedAt == null);
        });

        ConfigureAudio(modelBuilder);
        ConfigureSegments(modelBuilder);
        ConfigureSchedule(modelBuilder);
        ConfigureRundowns(modelBuilder);
        ConfigureAccounts(modelBuilder);
        ConfigureOtp(modelBuilder);
        ConfigureNotifications(modelBuilder);
        ConfigureDevices(modelBuilder);
        ConfigurePreparedShows(modelBuilder);
        ConfigureRecordings(modelBuilder);
        ConfigurePlays(modelBuilder);
        ConfigurePlayout(modelBuilder);
        ConfigureMusic(modelBuilder);

        modelBuilder.Entity<AuditEntry>(entry =>
        {
            entry.ToTable("audit_log");
            entry.Property(e => e.ActorName).HasMaxLength(200);
            entry.Property(e => e.Action).HasMaxLength(64);
            entry.Property(e => e.ObjectType).HasMaxLength(32);
            entry.Property(e => e.ObjectLabel).HasMaxLength(254);
            entry.Property(e => e.Before).HasColumnType("jsonb");
            entry.Property(e => e.After).HasColumnType("jsonb");
            entry.HasOne<Station>().WithMany().HasForeignKey(e => e.StationId).OnDelete(DeleteBehavior.Restrict);
            entry.HasIndex(e => new { e.At, e.Id });
        });
    }

    private static void ConfigureStationAssets(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<StationAsset>(asset =>
        {
            var kinds = Enum.GetValues<AssetKind>().ToDictionary(
                kind => kind,
                kind => JsonNamingPolicy.SnakeCaseLower.ConvertName(kind.ToString()));
            var kindsByName = kinds.ToDictionary(pair => pair.Value, pair => pair.Key);
            asset.ToTable("station_asset", table => table.HasCheckConstraint(
                "ck_station_asset_kind", $"kind IN ({string.Join(", ", kinds.Values.Select(name => $"'{name}'"))})"));
            asset.Property(a => a.Kind).HasMaxLength(16)
                .HasConversion(kind => kinds[kind], name => kindsByName[name]);
            asset.Property(a => a.ContentType).HasMaxLength(32);
            asset.Property(a => a.Hash).HasMaxLength(64);
            asset.HasOne<Station>().WithMany().HasForeignKey(a => a.StationId).OnDelete(DeleteBehavior.Restrict);
            asset.HasIndex(a => new { a.StationId, a.Kind }).IsUnique();
        });

    private static void ConfigureAccounts(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>(user =>
        {
            user.ToTable("app_user");
            user.Property(u => u.Email).HasMaxLength(254);
            user.Property(u => u.Name).HasMaxLength(200);
            user.Property(u => u.PasswordHash).HasMaxLength(200);
            user.HasOne<Station>().WithMany().HasForeignKey(u => u.StationId).OnDelete(DeleteBehavior.Restrict);
            user.HasMany(u => u.Grants).WithOne().HasForeignKey(g => g.UserId).OnDelete(DeleteBehavior.Cascade);
            user.HasIndex(u => u.Email).IsUnique().HasFilter("deleted_at IS NULL");
            user.HasQueryFilter(u => u.DeletedAt == null);
        });

        var roles = Enum.GetValues<Role>().ToDictionary(
            role => role,
            role => JsonNamingPolicy.SnakeCaseLower.ConvertName(role.ToString()));
        var rolesByName = roles.ToDictionary(pair => pair.Value, pair => pair.Key);
        modelBuilder.Entity<RoleGrant>(grant =>
        {
            grant.ToTable("role_grant", table =>
            {
                table.HasCheckConstraint(
                    "ck_role_grant_role",
                    $"role IN ({string.Join(", ", roles.Values.Select(name => $"'{name}'"))})");
                table.HasCheckConstraint("ck_role_grant_admin_scope", "role <> 'admin' OR show_id IS NULL");
            });
            grant.Property(g => g.Role).HasMaxLength(32)
                .HasConversion(role => roles[role], name => rolesByName[name]);
            grant.HasOne<Station>().WithMany().HasForeignKey(g => g.StationId).OnDelete(DeleteBehavior.Restrict);
            grant.HasOne<Show>().WithMany().HasForeignKey(g => g.ShowId).OnDelete(DeleteBehavior.Restrict);
            grant.HasIndex(g => new { g.UserId, g.Role, g.ShowId }).IsUnique().AreNullsDistinct(false);
        });

        modelBuilder.Entity<UserSession>(session =>
        {
            session.ToTable("user_session");
            session.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            session.HasOne<AppUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
            session.HasIndex(s => s.TokenHash).IsUnique();
            session.HasIndex(s => s.ExpiresAt);
        });

        modelBuilder.Entity<UserInvitation>(invitation =>
        {
            invitation.ToTable("user_invitation");
            invitation.HasOne<Station>().WithMany().HasForeignKey(i => i.StationId).OnDelete(DeleteBehavior.Restrict);
            invitation.HasOne<AppUser>().WithMany().HasForeignKey(i => i.UserId).OnDelete(DeleteBehavior.Cascade);
            invitation.HasIndex(i => i.UserId).IsUnique();
            invitation.HasIndex(i => i.TokenHash).IsUnique();
        });
    }

    private static void ConfigureOtp(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserOtp>(otp =>
        {
            otp.ToTable("user_otp");
            otp.HasOne<Station>().WithMany().HasForeignKey(o => o.StationId).OnDelete(DeleteBehavior.Restrict);
            otp.HasOne<AppUser>().WithMany().HasForeignKey(o => o.UserId).OnDelete(DeleteBehavior.Cascade);
            otp.HasIndex(o => o.UserId).IsUnique();
        });

        modelBuilder.Entity<RecoveryCode>(code =>
        {
            code.ToTable("recovery_code");
            code.HasOne<Station>().WithMany().HasForeignKey(c => c.StationId).OnDelete(DeleteBehavior.Restrict);
            code.HasOne<AppUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
            code.HasIndex(c => new { c.UserId, c.CodeHash }).IsUnique();
        });

        modelBuilder.Entity<TrustedDevice>(device =>
        {
            device.ToTable("trusted_device");
            device.Property(d => d.Name).HasMaxLength(DeviceService.MaxDeviceNameLength);
            device.HasOne<Station>().WithMany().HasForeignKey(d => d.StationId).OnDelete(DeleteBehavior.Restrict);
            device.HasOne<AppUser>().WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
            device.HasIndex(d => new { d.UserId, d.TokenHash }).IsUnique();
        });
    }

    private static void ConfigureNotifications(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Notification>(notification =>
        {
            notification.ToTable("notification");
            notification.Property(n => n.Type).HasMaxLength(64);
            notification.Property(n => n.Data).HasColumnType("jsonb");
            notification.HasOne<Station>().WithMany().HasForeignKey(n => n.StationId)
                .OnDelete(DeleteBehavior.Restrict);
            notification.HasOne<AppUser>().WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);
            notification.HasIndex(n => new { n.UserId, n.CreatedAt });
            notification.HasIndex(n => n.CreatedAt).HasFilter("mail_queued_at IS NULL")
                .HasDatabaseName("ix_notification_waiting");
        });

        modelBuilder.Entity<KnownDevice>(device =>
        {
            device.ToTable("known_device");
            device.HasOne<Station>().WithMany().HasForeignKey(d => d.StationId).OnDelete(DeleteBehavior.Restrict);
            device.HasOne<AppUser>().WithMany().HasForeignKey(d => d.UserId).OnDelete(DeleteBehavior.Cascade);
            device.HasIndex(d => new { d.UserId, d.TokenHash }).IsUnique();
        });
    }

    private static void ConfigureMusic(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Track>(track =>
        {
            track.ToTable("track", table =>
            {
                table.HasCheckConstraint("ck_track_bpm",
                    $"bpm BETWEEN {MusicRules.MinBpm} AND {MusicRules.MaxBpm}");
                table.HasCheckConstraint("ck_track_energy",
                    $"energy BETWEEN {MusicRules.MinEnergy} AND {MusicRules.MaxEnergy}");
            });
            track.Ignore(t => t.Cues);
            track.Property(t => t.AzuraCastId).HasColumnName("azuracast_id");
            track.Property(t => t.MediaRef).HasMaxLength(64);
            track.Property(t => t.Path).HasMaxLength(500);
            track.Property(t => t.Title).HasMaxLength(MusicRules.MaxTextLength);
            track.Property(t => t.Artist).HasMaxLength(MusicRules.MaxTextLength);
            track.Property(t => t.Album).HasMaxLength(MusicRules.MaxAlbumLength);
            track.Property(t => t.Genre).HasMaxLength(MusicRules.MaxTextLength);
            track.Property(t => t.Isrc).HasMaxLength(Play.MaxIsrcLength);
            track.Property(t => t.Label).HasMaxLength(MusicRules.MaxCreditLength);
            track.Property(t => t.Composer).HasMaxLength(MusicRules.MaxCreditLength);
            track.Property(t => t.Language).HasMaxLength(8);
            track.HasOne<Station>().WithMany().HasForeignKey(t => t.StationId).OnDelete(DeleteBehavior.Restrict);
            track.HasOne<MusicCategory>().WithMany().HasForeignKey(t => t.CategoryId)
                .OnDelete(DeleteBehavior.SetNull);
            track.HasIndex(t => new { t.StationId, t.MediaRef }).IsUnique();
        });

        modelBuilder.Entity<TrackMedia>(media =>
        {
            media.ToTable("track_media");
            media.Property(m => m.MediaRef).HasMaxLength(64);
            media.HasOne<Station>().WithMany().HasForeignKey(m => m.StationId).OnDelete(DeleteBehavior.Restrict);
            media.HasOne<Track>().WithMany().HasForeignKey(m => m.TrackId).OnDelete(DeleteBehavior.Cascade);
            media.HasIndex(m => new { m.StationId, m.MediaRef }).IsUnique();
        });

        modelBuilder.Entity<MusicCategory>(category =>
        {
            category.ToTable("music_category", table => table.HasCheckConstraint(
                "ck_music_category_rest", $"title_rest_minutes BETWEEN 0 AND {RotationRule.MaxTitleMinutes}"));
            category.Property(c => c.Name).HasMaxLength(MusicCategory.MaxNameLength);
            category.HasOne<Station>().WithMany().HasForeignKey(c => c.StationId)
                .OnDelete(DeleteBehavior.Restrict);
            category.HasIndex(c => new { c.StationId, c.Name }).IsUnique().HasFilter("deleted_at IS NULL");
            category.HasQueryFilter(c => c.DeletedAt == null);
        });

        modelBuilder.Entity<AirLogFormat>(format =>
        {
            format.ToTable("air_log_format");
            format.Property(f => f.Name).HasMaxLength(AirLogFormat.MaxNameLength);
            format.Property(f => f.Layout).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web),
                text => JsonSerializer.Deserialize<AirLogLayout>(text, JsonSerializerOptions.Web)!,
                new ValueComparer<AirLogLayout>(
                    (left, right) => JsonSerializer.Serialize(left, JsonSerializerOptions.Web)
                        == JsonSerializer.Serialize(right, JsonSerializerOptions.Web),
                    value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web)
                        .GetHashCode(StringComparison.Ordinal),
                    value => value));
            format.HasOne<Station>().WithMany().HasForeignKey(f => f.StationId).OnDelete(DeleteBehavior.Restrict);
            format.HasIndex(f => new { f.StationId, f.Name }).IsUnique().HasFilter("deleted_at IS NULL");
            format.HasQueryFilter(f => f.DeletedAt == null);
        });

        modelBuilder.Entity<Playlist>(playlist =>
        {
            playlist.ToTable("playlist", table => table.HasCheckConstraint(
                "ck_playlist_feed", "category_id IS NULL OR attached"));
            playlist.Property(p => p.AzuraCastId).HasColumnName("azuracast_id");
            playlist.Property(p => p.Name).HasMaxLength(Playlist.MaxNameLength);
            playlist.Property(p => p.Type).HasMaxLength(32);
            playlist.Property(p => p.Source).HasMaxLength(32);
            playlist.Property(p => p.FeedError).HasMaxLength(64);
            playlist.Property(p => p.Schedule).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web),
                text => JsonSerializer.Deserialize<List<PlaylistSchedule>>(text, JsonSerializerOptions.Web)!,
                new ValueComparer<List<PlaylistSchedule>>(
                    (left, right) => JsonSerializer.Serialize(left, JsonSerializerOptions.Web)
                        == JsonSerializer.Serialize(right, JsonSerializerOptions.Web),
                    value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web).GetHashCode(StringComparison.Ordinal),
                    value => value.ToList()));
            playlist.HasOne<Station>().WithMany().HasForeignKey(p => p.StationId)
                .OnDelete(DeleteBehavior.Restrict);
            playlist.HasOne<MusicCategory>().WithMany().HasForeignKey(p => p.CategoryId)
                .OnDelete(DeleteBehavior.SetNull);
            playlist.HasIndex(p => new { p.StationId, p.AzuraCastId }).IsUnique().HasFilter("deleted_at IS NULL");
            playlist.HasIndex(p => new { p.StationId, p.CategoryId }).IsUnique()
                .HasFilter("category_id IS NOT NULL AND deleted_at IS NULL");
            playlist.HasQueryFilter(p => p.DeletedAt == null);
        });

        modelBuilder.Entity<QuotaSlot>(slot =>
        {
            slot.ToTable("quota_slot", table =>
            {
                table.HasCheckConstraint("ck_quota_slot_days", $"days BETWEEN 1 AND {QuotaSlot.AllDays}");
                table.HasCheckConstraint("ck_quota_slot_threshold", "threshold BETWEEN 1 AND 100");
            });
            slot.Ignore(s => s.Window);
            slot.Property(s => s.Name).HasMaxLength(QuotaSlot.MaxNameLength);
            slot.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            slot.HasQueryFilter(s => s.DeletedAt == null);
        });

        ConfigureClocks(modelBuilder);

        modelBuilder.Entity<LibraryState>(state =>
        {
            state.ToTable("library_state");
            state.Property(s => s.Error).HasMaxLength(64);
            state.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            state.HasIndex(s => s.StationId).IsUnique();
        });
    }

    private static void ConfigureClocks(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RotationRule>(rule =>
        {
            rule.ToTable("rotation_rule", table => table.HasCheckConstraint(
                "ck_rotation_rule_minutes",
                $"title_minutes BETWEEN 0 AND {RotationRule.MaxTitleMinutes} "
                + $"AND artist_minutes BETWEEN 0 AND {RotationRule.MaxOtherMinutes} "
                + $"AND album_minutes BETWEEN 0 AND {RotationRule.MaxOtherMinutes}"));
            rule.HasOne<Station>().WithMany().HasForeignKey(r => r.StationId).OnDelete(DeleteBehavior.Restrict);
            rule.HasIndex(r => r.StationId).IsUnique();
        });

        modelBuilder.Entity<TrackForbiddenWindow>(window =>
        {
            window.ToTable("track_forbidden_window", table => table.HasCheckConstraint(
                "ck_track_forbidden_window_days", $"days BETWEEN 1 AND {QuotaSlot.AllDays}"));
            window.Ignore(w => w.Window);
            window.HasOne<Station>().WithMany().HasForeignKey(w => w.StationId).OnDelete(DeleteBehavior.Restrict);
            window.HasOne<Track>().WithMany().HasForeignKey(w => w.TrackId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MusicClock>(clock =>
        {
            clock.ToTable("clock");
            clock.Property(c => c.Name).HasMaxLength(MusicClock.MaxNameLength);
            clock.HasOne<Station>().WithMany().HasForeignKey(c => c.StationId).OnDelete(DeleteBehavior.Restrict);
            clock.HasMany(c => c.Slots).WithOne().HasForeignKey(s => s.ClockId).OnDelete(DeleteBehavior.Cascade);
            clock.HasIndex(c => new { c.StationId, c.Name }).IsUnique().HasFilter("deleted_at IS NULL");
            clock.HasQueryFilter(c => c.DeletedAt == null);
        });

        modelBuilder.Entity<MusicClockSlot>(slot =>
        {
            slot.ToTable("clock_slot");
            slot.HasOne<MusicCategory>().WithMany().HasForeignKey(s => s.CategoryId)
                .OnDelete(DeleteBehavior.SetNull);
            slot.HasIndex(s => new { s.ClockId, s.Position }).IsUnique();
        });

        modelBuilder.Entity<ClockHour>(hour =>
        {
            hour.ToTable("clock_hour", table => table.HasCheckConstraint("ck_clock_hour_order", "ends_at > starts_at"));
            hour.Property(h => h.Fingerprint).HasMaxLength(64);
            hour.HasOne<Station>().WithMany().HasForeignKey(h => h.StationId).OnDelete(DeleteBehavior.Restrict);
            hour.HasOne<MusicClock>().WithMany().HasForeignKey(h => h.ClockId).OnDelete(DeleteBehavior.Restrict);
            hour.HasMany(h => h.Picks).WithOne().HasForeignKey(p => p.HourId).OnDelete(DeleteBehavior.Cascade);
            hour.HasIndex(h => new { h.StationId, h.StartsAt }).IsUnique();
        });

        modelBuilder.Entity<ClockPick>(pick =>
        {
            pick.ToTable("clock_pick", table =>
            {
                table.HasCheckConstraint("ck_clock_pick_relaxed", "relaxed IN ('none', 'album', 'artist', 'title')");
                table.HasCheckConstraint("ck_clock_pick_gap", "(media_ref IS NULL) = (gap IS NOT NULL)");
            });
            pick.Property(p => p.MediaRef).HasMaxLength(64);
            pick.Property(p => p.Relaxed).HasMaxLength(16);
            pick.Property(p => p.Gap).HasMaxLength(16);
            pick.HasOne<Track>().WithMany().HasForeignKey(p => p.TrackId).OnDelete(DeleteBehavior.SetNull);
            pick.HasOne<PlayoutItem>().WithMany().HasForeignKey(p => p.PlayoutItemId)
                .OnDelete(DeleteBehavior.SetNull);
            pick.HasIndex(p => new { p.HourId, p.Position }).IsUnique();
        });
    }

    private static void ConfigurePreparedShows(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PreparedShow>(show =>
        {
            show.ToTable("prepared_show", table =>
            {
                table.HasCheckConstraint("ck_prepared_show_order", "ends_at > starts_at");
                table.HasCheckConstraint(
                    "ck_prepared_show_air_state", "air_state IN ('waiting', 'open', 'live', 'unavailable', 'ended')");
                table.HasCheckConstraint("ck_prepared_show_hold", "hold IN ('slot', 'empty', 'plugin')");
            });
            show.Property(s => s.AirState).HasMaxLength(16);
            show.Property(s => s.Hold).HasMaxLength(16);
            show.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            show.HasOne<MusicClock>().WithMany().HasForeignKey(s => s.ClockId).OnDelete(DeleteBehavior.Restrict);
            show.HasMany(s => s.Items).WithOne().HasForeignKey(i => i.PreparedShowId)
                .OnDelete(DeleteBehavior.Cascade);
            show.HasIndex(s => new { s.StationId, s.Date, s.BlockKey }).IsUnique();
        });

        modelBuilder.Entity<PreparedItem>(item =>
        {
            item.ToTable("prepared_item", table =>
            {
                table.HasCheckConstraint(
                    "ck_prepared_item_voice",
                    "num_nulls(sound_id, sound_version_id, voice_title, voice_ms) IN (0, 4) "
                    + "AND (sound_id IS NULL OR (track_id IS NULL AND gap IS NULL))");
                table.HasCheckConstraint(
                    "ck_prepared_item_mix",
                    "num_nulls(voice_lead_ms, next_lead_ms, music_duck_db) = 3 OR (sound_id IS NOT NULL "
                    + "AND num_nulls(voice_lead_ms, next_lead_ms, music_duck_db) = 0 "
                    + "AND voice_lead_ms >= 0 AND next_lead_ms >= 0 AND music_duck_db BETWEEN -24 AND 0)");
            });
            item.Ignore(i => i.IsVoice);
            item.Ignore(i => i.Mix);
            item.Property(i => i.Gap).HasMaxLength(16);
            item.Property(i => i.VoiceTitle).HasMaxLength(PlayoutRules.MaxLabelLength);
            item.HasOne<Track>().WithMany().HasForeignKey(i => i.TrackId).OnDelete(DeleteBehavior.SetNull);
            item.HasIndex(i => new { i.PreparedShowId, i.Position });
        });
    }

    private static void ConfigureRecordings(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Recording>(recording =>
        {
            recording.ToTable("recording", table =>
            {
                table.HasCheckConstraint(
                    "ck_recording_air_state", "air_state IN ('waiting', 'open', 'live', 'unavailable', 'ended')");
                table.HasCheckConstraint("ck_recording_hold", "hold IN ('slot', 'empty', 'plugin')");
            });
            recording.Property(r => r.AirState).HasMaxLength(16);
            recording.Property(r => r.Hold).HasMaxLength(16);
            recording.Property(r => r.Title).HasMaxLength(RecordingRules.MaxTitleLength);
            recording.Property(r => r.DeclaredHash).HasMaxLength(64);
            recording.HasOne<Station>().WithMany().HasForeignKey(r => r.StationId).OnDelete(DeleteBehavior.Restrict);
            recording.HasOne<Show>().WithMany().HasForeignKey(r => r.ShowId).OnDelete(DeleteBehavior.Restrict);
            recording.HasMany(r => r.Parts).WithOne().HasForeignKey(p => p.RecordingId)
                .OnDelete(DeleteBehavior.Cascade);

            // Une seule émission par créneau.
            recording.HasIndex(r => new { r.StationId, r.Date, r.BlockKey }).IsUnique();
        });

        modelBuilder.Entity<RecordingPart>(part =>
        {
            part.ToTable("recording_part", table => table.HasCheckConstraint(
                "ck_recording_part_declared", "num_nulls(declared_sha256, declared_size, declared_name) IN (0, 3)"));
            part.Property(p => p.DeclaredSha256).HasMaxLength(64);
            part.Property(p => p.DeclaredName).HasMaxLength(AudioRules.MaxFileNameLength);
            part.HasOne<Station>().WithMany().HasForeignKey(p => p.StationId).OnDelete(DeleteBehavior.Restrict);
            part.HasOne<AudioAsset>().WithMany().HasForeignKey(p => p.AudioAssetId).OnDelete(DeleteBehavior.Restrict);
            part.HasMany(p => p.Tracks).WithOne().HasForeignKey(t => t.PartId).OnDelete(DeleteBehavior.Cascade);
            part.HasIndex(p => new { p.RecordingId, p.Position });
        });

        modelBuilder.Entity<RecordingTrack>(track =>
        {
            track.ToTable("recording_track", table =>
            {
                table.HasCheckConstraint("ck_recording_track_offset", "offset_ms >= 0");
                table.HasCheckConstraint("ck_recording_track_duration", "duration_ms > 0");
            });
            track.Property(t => t.Isrc).HasMaxLength(Play.MaxIsrcLength);
            track.Property(t => t.Title).HasMaxLength(RecordingRules.MaxTitleLength);
            track.Property(t => t.Artist).HasMaxLength(RecordingRules.MaxTitleLength);
            track.HasIndex(t => new { t.PartId, t.OffsetMs });
        });

        modelBuilder.Entity<RecordingAlert>(alert =>
        {
            alert.ToTable("recording_alert");
            alert.HasOne<Station>().WithMany().HasForeignKey(a => a.StationId).OnDelete(DeleteBehavior.Restrict);
            alert.HasOne<Show>().WithMany().HasForeignKey(a => a.ShowId).OnDelete(DeleteBehavior.Cascade);
            alert.HasIndex(a => new { a.StationId, a.ShowId, a.StartsAt }).IsUnique();
        });

        modelBuilder.Entity<DeclaredTrack>(track =>
        {
            track.ToTable("declared_track", table =>
                table.HasCheckConstraint("ck_declared_track_order", "part_ended_at > started_at"));
            track.Property(t => t.Title).HasMaxLength(RecordingRules.MaxTitleLength);
            track.Property(t => t.Artist).HasMaxLength(RecordingRules.MaxTitleLength);
            track.Property(t => t.Isrc).HasMaxLength(Play.MaxIsrcLength);
            track.HasOne<Station>().WithMany().HasForeignKey(t => t.StationId).OnDelete(DeleteBehavior.Restrict);
            track.HasOne<PlayoutItem>().WithMany().HasForeignKey(t => t.PlayoutItemId)
                .OnDelete(DeleteBehavior.Restrict);
            track.HasIndex(t => new { t.PlayoutItemId, t.RecordingTrackId }).IsUnique();
            track.HasIndex(t => new { t.StationId, t.StartedAt });
        });
    }

    private static void ConfigurePlays(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Play>(play =>
        {
            play.ToTable("play", table =>
            {
                table.HasCheckConstraint("ck_play_origin", "origin IN ('h24', 'studio')");
                table.HasCheckConstraint("ck_play_order", "ended_at >= started_at");
            });
            play.Property(p => p.EventId).HasMaxLength(64);
            play.Property(p => p.Origin).HasMaxLength(16);
            play.Property(p => p.MediaRef).HasMaxLength(64);
            play.Property(p => p.Title).HasMaxLength(Play.MaxTextLength);
            play.Property(p => p.Artist).HasMaxLength(Play.MaxTextLength);
            play.Property(p => p.Isrc).HasMaxLength(Play.MaxIsrcLength);
            play.Property(p => p.Fingerprint).HasMaxLength(64);
            play.HasOne<Station>().WithMany().HasForeignKey(p => p.StationId).OnDelete(DeleteBehavior.Restrict);
            play.HasIndex(p => new { p.StationId, p.EventId }).IsUnique();
            play.HasIndex(p => new { p.StationId, p.StartedAt });

            // Sans clé étrangère : le journal garde un passage même si l'élément ou le son est inconnu du portail.
            play.HasIndex(p => p.PlanItemId).HasFilter("plan_item_id IS NOT NULL");
        });

        modelBuilder.Entity<ListenerSample>(sample =>
        {
            sample.ToTable("listener_sample");
            sample.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            sample.HasIndex(s => new { s.StationId, s.At });
        });

        modelBuilder.Entity<ListenerStatPeriod>(period =>
        {
            period.ToTable("listener_stat_period", table =>
            {
                table.HasCheckConstraint("ck_listener_stat_period_span", "span IN ('day', 'week', 'month')");

                // Un trou n'a ni chiffre ni zéro ; une période relevée les a tous.
                table.HasCheckConstraint(
                    "ck_listener_stat_period_status",
                    "(status = 'collected' AND cause IS NULL AND num_nulls(listeners, connections, listen_seconds, "
                    + "bot_listeners, bot_connections, bot_seconds) = 0) OR (status = 'missing' "
                    + "AND cause IN ('expired', 'purged', 'unproven') AND num_nonnulls(listeners, connections, "
                    + "listen_seconds, bot_listeners, bot_connections, bot_seconds) = 0)");
            });
            period.Property(p => p.Span).HasMaxLength(8);
            period.Property(p => p.Status).HasMaxLength(16);
            period.Property(p => p.Cause).HasMaxLength(16);
            period.HasOne<Station>().WithMany().HasForeignKey(p => p.StationId).OnDelete(DeleteBehavior.Restrict);
            period.HasOne<Show>().WithMany().HasForeignKey(p => p.ShowId).OnDelete(DeleteBehavior.Restrict);
            period.HasIndex(p => new { p.StationId, p.ShowId, p.Span, p.StartsOn })
                .IsUnique().AreNullsDistinct(false);
            period.HasMany(p => p.Lines).WithOne().HasForeignKey(l => l.PeriodId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ListenerStatLine>(line =>
        {
            line.ToTable("listener_stat_line", table => table.HasCheckConstraint(
                "ck_listener_stat_line_dimension",
                "dimension IN ('country', 'region', 'city', 'device', 'os', 'client', 'bot')"));
            line.Property(l => l.Dimension).HasMaxLength(16);
            line.Property(l => l.Country).HasMaxLength(2);
            line.Property(l => l.Region).HasMaxLength(150);
            line.Property(l => l.Value).HasMaxLength(ListenerStatLine.MaxValueLength);
            line.HasOne<Station>().WithMany().HasForeignKey(l => l.StationId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PlayCursor>(cursor =>
        {
            cursor.ToTable("play_cursor");
            cursor.Property(c => c.Source).HasMaxLength(32);
            cursor.Property(c => c.Cursor).HasMaxLength(200);
            cursor.HasOne<Station>().WithMany().HasForeignKey(c => c.StationId).OnDelete(DeleteBehavior.Restrict);
            cursor.HasIndex(c => new { c.StationId, c.Source }).IsUnique();
        });

        modelBuilder.Entity<PlayGap>(gap =>
        {
            gap.ToTable("play_gap", table => table.HasCheckConstraint(
                "ck_play_gap_status", "status IN ('open', 'filled', 'lost')"));
            gap.Property(g => g.Status).HasMaxLength(16);
            gap.HasOne<Station>().WithMany().HasForeignKey(g => g.StationId).OnDelete(DeleteBehavior.Restrict);

            // Un seul trou ouvert à la fois par station.
            gap.HasIndex(g => g.StationId).IsUnique().HasFilter("status = 'open'");
        });
    }

    private static void ConfigureAudio(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ShowImage>(image =>
        {
            image.ToTable("show_image");
            image.Property(i => i.ContentType).HasMaxLength(32);
            image.Property(i => i.Hash).HasMaxLength(64);
            image.HasOne<Station>().WithMany().HasForeignKey(i => i.StationId).OnDelete(DeleteBehavior.Restrict);
            image.HasOne<Show>().WithOne().HasForeignKey<ShowImage>(i => i.ShowId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AudioAsset>(asset =>
        {
            asset.ToTable("audio_asset", table =>
            {
                table.HasCheckConstraint(
                    "ck_audio_asset_kind", "kind IN ('segment', 'spot', 'jingle', 'music', 'fallback', 'recorded')");
                table.HasCheckConstraint("ck_audio_asset_status", "status IN ('processing', 'ready', 'rejected')");
                table.HasCheckConstraint(
                    "ck_audio_asset_edit_status", "edit_status IN ('rendering', 'failed')");
                table.HasCheckConstraint("ck_audio_asset_owner", "num_nonnulls(owner_id, device_id) = 1");
            });
            asset.Property(a => a.EditStatus).HasMaxLength(16);
            asset.Property(a => a.Kind).HasMaxLength(16);
            asset.Property(a => a.Title).HasMaxLength(AudioRules.MaxTitleLength);
            asset.Property(a => a.Status).HasMaxLength(16);
            asset.Property(a => a.Rejection).HasMaxLength(32);
            asset.Property(a => a.Sha256).HasMaxLength(64);
            asset.HasOne<Station>().WithMany().HasForeignKey(a => a.StationId).OnDelete(DeleteBehavior.Restrict);
            asset.HasOne<AppUser>().WithMany().HasForeignKey(a => a.OwnerId).OnDelete(DeleteBehavior.Restrict);
            asset.HasOne<Device>().WithMany().HasForeignKey(a => a.DeviceId).OnDelete(DeleteBehavior.Restrict);
            asset.HasOne<Show>().WithMany().HasForeignKey(a => a.ShowId).OnDelete(DeleteBehavior.Restrict);
            asset.HasMany(a => a.Versions).WithOne().HasForeignKey(v => v.AssetId).OnDelete(DeleteBehavior.Cascade);
            asset.HasOne<AudioVersion>().WithMany().HasForeignKey(a => a.CurrentVersionId)
                .OnDelete(DeleteBehavior.SetNull);
            asset.HasIndex(a => new { a.StationId, a.CreatedAt });
            asset.HasQueryFilter(a => a.DeletedAt == null);
        });

        modelBuilder.Entity<AudioVersion>(version =>
        {
            version.ToTable("audio_version", table => table.HasCheckConstraint(
                "ck_audio_version_origin", "origin IN ('upload', 'recording', 'edit', 'montage', 'correction')"));
            version.Property(v => v.Origin).HasMaxLength(16);
            version.Property(v => v.OriginalName).HasMaxLength(AudioRules.MaxFileNameLength);
            version.Property(v => v.Format).HasMaxLength(16);
            version.Property(v => v.Sha256).HasMaxLength(64);
            version.Property(v => v.SilentChannel).HasMaxLength(8);
            version.Property(v => v.Edits).HasColumnType("jsonb");
            version.Property(v => v.AzuracastMediaId).HasMaxLength(64);
            version.HasIndex(v => new { v.AssetId, v.Number }).IsUnique();
            version.HasOne<MontageTask>().WithMany().HasForeignKey(v => v.MontageTaskId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AudioUpload>(upload =>
        {
            upload.ToTable("audio_upload");
            upload.Property(u => u.FileName).HasMaxLength(AudioRules.MaxFileNameLength);
            upload.Property(u => u.Fingerprint).HasMaxLength(64);
            upload.HasOne<Station>().WithMany().HasForeignKey(u => u.StationId).OnDelete(DeleteBehavior.Restrict);
            upload.HasOne<AppUser>().WithMany().HasForeignKey(u => u.OwnerId).OnDelete(DeleteBehavior.Cascade);
            upload.HasOne<Device>().WithMany().HasForeignKey(u => u.DeviceId).OnDelete(DeleteBehavior.Cascade);
            upload.ToTable(table => table.HasCheckConstraint(
                "ck_audio_upload_owner", "num_nonnulls(owner_id, device_id) = 1"));
            upload.HasOne<Show>().WithMany().HasForeignKey(u => u.ShowId).OnDelete(DeleteBehavior.Cascade);
            upload.HasOne<Campaign>().WithMany().HasForeignKey(u => u.CampaignId).OnDelete(DeleteBehavior.Cascade);
            upload.HasIndex(u => new { u.OwnerId, u.ShowId, u.Fingerprint });
            upload.HasOne<MontageTask>().WithMany().HasForeignKey(u => u.MontageTaskId)
                .OnDelete(DeleteBehavior.Cascade);
            upload.ToTable(table => table.HasCheckConstraint(
                "ck_audio_upload_target",
                "num_nonnulls(show_id, campaign_id, NULLIF(is_jingle, false), montage_task_id, recording_part_id) = 1"));
            upload.HasOne<RecordingPart>().WithMany().HasForeignKey(u => u.RecordingPartId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MontageTask>(task =>
        {
            task.ToTable("montage_task", table =>
            {
                table.HasCheckConstraint(
                    "ck_montage_task_status",
                    "status IN ('open', 'assigned', 'delivered', 'returned', 'accepted', 'cancelled')");
                table.HasCheckConstraint("ck_montage_task_render", "render_status IN ('processing', 'failed')");
            });
            task.Property(t => t.Status).HasMaxLength(16);
            task.Property(t => t.RenderStatus).HasMaxLength(16);
            task.Property(t => t.RenderError).HasMaxLength(32);
            task.Property(t => t.Instructions).HasMaxLength(MontageRules.MaxInstructionsLength);
            task.Property(t => t.ReturnReason).HasMaxLength(MontageRules.MaxReasonLength);
            task.HasOne<Station>().WithMany().HasForeignKey(t => t.StationId).OnDelete(DeleteBehavior.Restrict);
            task.HasOne<Show>().WithMany().HasForeignKey(t => t.ShowId).OnDelete(DeleteBehavior.Restrict);
            task.HasOne<AudioAsset>().WithMany().HasForeignKey(t => t.AssetId).OnDelete(DeleteBehavior.Restrict);
            task.HasOne<AppUser>().WithMany().HasForeignKey(t => t.RequestedById).OnDelete(DeleteBehavior.Restrict);
            task.HasOne<AppUser>().WithMany().HasForeignKey(t => t.EditorId).OnDelete(DeleteBehavior.Restrict);

            // Une seule tâche en cours par son, même créée depuis deux écrans.
            task.HasIndex(t => t.AssetId).IsUnique()
                .HasFilter("status IN ('open', 'assigned', 'delivered', 'returned') AND deleted_at IS NULL");
            task.HasIndex(t => new { t.StationId, t.CreatedAt });
            task.HasQueryFilter(t => t.DeletedAt == null);
        });

        modelBuilder.Entity<MontageComment>(comment =>
        {
            comment.ToTable("montage_comment");
            comment.Property(c => c.Text).HasMaxLength(MontageRules.MaxCommentLength);
            comment.HasOne<Station>().WithMany().HasForeignKey(c => c.StationId).OnDelete(DeleteBehavior.Restrict);
            comment.HasOne<MontageTask>().WithMany().HasForeignKey(c => c.TaskId).OnDelete(DeleteBehavior.Cascade);
            comment.HasOne<AppUser>().WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.Restrict);
            comment.HasIndex(c => c.TaskId);
            comment.HasQueryFilter(c => c.DeletedAt == null);
        });
    }

    private static void ConfigurePlanning(ModelBuilder modelBuilder)
    {
        // Sans extension, PostgreSQL ne sait pas exclure à la fois une station et une plage horaire.
        modelBuilder.HasPostgresExtension("btree_gist");

        modelBuilder.Entity<Availability>(availability =>
        {
            availability.ToTable("availability", table => table.HasCheckConstraint(
                "ck_availability_days", "days BETWEEN 1 AND 127"));
            availability.HasOne<Station>().WithMany().HasForeignKey(a => a.StationId)
                .OnDelete(DeleteBehavior.Restrict);
            availability.HasOne<AppUser>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
            availability.HasQueryFilter(a => a.DeletedAt == null);
        });

        modelBuilder.Entity<Absence>(absence =>
        {
            absence.ToTable("absence", table => table.HasCheckConstraint("ck_absence_order", "\"to\" >= \"from\""));
            absence.HasOne<Station>().WithMany().HasForeignKey(a => a.StationId).OnDelete(DeleteBehavior.Restrict);
            absence.HasOne<AppUser>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Cascade);
            absence.HasIndex(a => new { a.StationId, a.To });
            absence.HasQueryFilter(a => a.DeletedAt == null);
        });

        modelBuilder.Entity<Replacement>(replacement =>
        {
            replacement.ToTable("replacement", table => table.HasCheckConstraint(
                "ck_replacement_status",
                "status IN ('proposed', 'accepted', 'approved', 'declined', 'rejected', 'cancelled', 'expired', 'lapsed')"));
            replacement.Property(r => r.Status).HasMaxLength(16);
            replacement.HasOne<Station>().WithMany().HasForeignKey(r => r.StationId)
                .OnDelete(DeleteBehavior.Restrict);
            replacement.HasOne<Show>().WithMany().HasForeignKey(r => r.ShowId).OnDelete(DeleteBehavior.Restrict);
            replacement.HasOne<AppUser>().WithMany().HasForeignKey(r => r.AbsentId).OnDelete(DeleteBehavior.Cascade);
            replacement.HasOne<AppUser>().WithMany().HasForeignKey(r => r.SubstituteId)
                .OnDelete(DeleteBehavior.Cascade);
            replacement.HasOne<AppUser>().WithMany().HasForeignKey(r => r.DecidedById)
                .OnDelete(DeleteBehavior.SetNull);

            // Une seule demande en cours par personne et par créneau.
            replacement.HasIndex(r => new { r.ShowId, r.Date, r.SlotKey, r.AbsentId }).IsUnique()
                .HasFilter("status IN ('proposed', 'accepted', 'approved') AND deleted_at IS NULL");
            replacement.HasIndex(r => new { r.StationId, r.Date });
            replacement.HasQueryFilter(r => r.DeletedAt == null);
        });

        // La contrainte d'exclusion est écrite dans la migration : EF Core ne sait pas la décrire.
        modelBuilder.Entity<StudioBooking>(booking =>
        {
            booking.ToTable("studio_booking", table => table.HasCheckConstraint(
                "ck_studio_booking_order", "ends_at > starts_at"));
            booking.Property(b => b.Reason).HasMaxLength(PlanningRules.MaxReasonLength);
            booking.HasOne<Station>().WithMany().HasForeignKey(b => b.StationId).OnDelete(DeleteBehavior.Restrict);
            booking.HasOne<AppUser>().WithMany().HasForeignKey(b => b.UserId).OnDelete(DeleteBehavior.Cascade);
            booking.HasIndex(b => new { b.StationId, b.EndsAt });
            booking.HasQueryFilter(b => b.DeletedAt == null);
        });

        modelBuilder.Entity<CalendarFeed>(feed =>
        {
            feed.ToTable("calendar_feed");
            feed.HasOne<Station>().WithMany().HasForeignKey(f => f.StationId).OnDelete(DeleteBehavior.Restrict);
            feed.HasOne<AppUser>().WithMany().HasForeignKey(f => f.UserId).OnDelete(DeleteBehavior.Cascade);
            feed.HasIndex(f => f.UserId).IsUnique();
            feed.HasIndex(f => f.TokenHash).IsUnique();
        });
    }

    private static void ConfigureAds(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Advertiser>(advertiser =>
        {
            advertiser.ToTable("advertiser");
            advertiser.Property(a => a.Name).HasMaxLength(CampaignRules.MaxNameLength);
            advertiser.Property(a => a.Sector).HasMaxLength(16);
            advertiser.Property(a => a.Contact).HasMaxLength(CampaignRules.MaxContactLength);
            advertiser.Property(a => a.ExternalRef).HasMaxLength(CampaignRules.MaxExternalRefLength);
            advertiser.HasOne<Station>().WithMany().HasForeignKey(a => a.StationId).OnDelete(DeleteBehavior.Restrict);
            advertiser.HasIndex(a => new { a.StationId, a.Name });
            advertiser.HasQueryFilter(a => a.DeletedAt == null);
        });

        modelBuilder.Entity<Campaign>(campaign =>
        {
            campaign.ToTable("campaign", table => table.HasCheckConstraint(
                "ck_campaign_status", "status IN ('draft', 'approved', 'paused', 'cancelled', 'closed')"));
            campaign.Property(c => c.Name).HasMaxLength(CampaignRules.MaxNameLength);
            campaign.Property(c => c.ExternalRef).HasMaxLength(CampaignRules.MaxExternalRefLength);
            campaign.Property(c => c.Status).HasMaxLength(16);
            campaign.Property(c => c.Revision).IsConcurrencyToken();
            campaign.HasOne<Station>().WithMany().HasForeignKey(c => c.StationId).OnDelete(DeleteBehavior.Restrict);
            campaign.HasOne<Advertiser>().WithMany().HasForeignKey(c => c.AdvertiserId)
                .OnDelete(DeleteBehavior.Restrict);
            campaign.HasMany(c => c.Windows).WithOne().HasForeignKey(w => w.CampaignId)
                .OnDelete(DeleteBehavior.Cascade);
            campaign.HasIndex(c => new { c.StationId, c.EndDate });
            campaign.HasQueryFilter(c => c.DeletedAt == null);
        });

        modelBuilder.Entity<CampaignWindow>(window => window.ToTable("campaign_window"));

        modelBuilder.Entity<CampaignClosure>(closure =>
        {
            closure.ToTable("campaign_closure");
            closure.HasOne<Station>().WithMany().HasForeignKey(c => c.StationId).OnDelete(DeleteBehavior.Restrict);
            closure.HasOne<Campaign>().WithMany().HasForeignKey(c => c.CampaignId).OnDelete(DeleteBehavior.Restrict);
            closure.HasIndex(c => c.CampaignId).IsUnique();
        });

        modelBuilder.Entity<CampaignAdjustment>(adjustment =>
        {
            adjustment.ToTable("campaign_adjustment", table => table.HasCheckConstraint(
                "ck_campaign_adjustment_kind", "kind IN ('late_proof', 'withdrawal')"));
            adjustment.Property(a => a.Kind).HasMaxLength(16);
            adjustment.Property(a => a.Reason).HasMaxLength(AdClosureRules.MaxReasonLength);
            adjustment.HasOne<Station>().WithMany().HasForeignKey(a => a.StationId).OnDelete(DeleteBehavior.Restrict);
            adjustment.HasOne<CampaignClosure>().WithMany().HasForeignKey(a => a.ClosureId)
                .OnDelete(DeleteBehavior.Restrict);
            adjustment.HasIndex(a => new { a.ClosureId, a.Number }).IsUnique();
            adjustment.HasIndex(a => new { a.ClosureId, a.PlacementId, a.Kind }).IsUnique();
        });

        modelBuilder.Entity<ApiKey>(key =>
        {
            key.ToTable("api_key");
            key.Property(k => k.Name).HasMaxLength(Billing.ApiKeys.MaxNameLength);
            key.HasOne<Station>().WithMany().HasForeignKey(k => k.StationId).OnDelete(DeleteBehavior.Restrict);
            key.HasIndex(k => k.TokenHash).IsUnique();
        });

        modelBuilder.Entity<Spot>(spot =>
        {
            spot.ToTable("spot", table => table.HasCheckConstraint(
                "ck_spot_status", "status IN ('pending', 'approved', 'rejected')"));
            spot.Property(s => s.Status).HasMaxLength(16);
            spot.Property(s => s.RejectionReason).HasMaxLength(CampaignRules.MaxReasonLength);
            spot.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            spot.HasOne<Campaign>().WithMany().HasForeignKey(s => s.CampaignId).OnDelete(DeleteBehavior.Cascade);
            spot.HasOne<AudioAsset>().WithMany().HasForeignKey(s => s.AudioAssetId).OnDelete(DeleteBehavior.Restrict);
            spot.HasIndex(s => s.CampaignId);
            spot.HasQueryFilter(s => s.DeletedAt == null);
        });

        modelBuilder.Entity<AdBreakTemplate>(screen =>
        {
            screen.ToTable("ad_break_template", table => table.HasCheckConstraint(
                "ck_ad_break_template_mode", "mode IN ('soft', 'strict')"));
            screen.Property(s => s.Name).HasMaxLength(AdBreakRules.MaxNameLength);
            screen.Property(s => s.Mode).HasMaxLength(8);
            screen.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            screen.HasOne<AudioAsset>().WithMany().HasForeignKey(s => s.OpeningJingleId)
                .OnDelete(DeleteBehavior.Restrict);
            screen.HasOne<AudioAsset>().WithMany().HasForeignKey(s => s.ClosingJingleId)
                .OnDelete(DeleteBehavior.Restrict);
            screen.HasQueryFilter(s => s.DeletedAt == null);
        });

        modelBuilder.Entity<AdBreak>(screen =>
        {
            screen.ToTable("ad_break", table => table.HasCheckConstraint(
                "ck_ad_break_mode", "mode IN ('soft', 'strict')"));
            screen.Property(b => b.Name).HasMaxLength(AdBreakRules.MaxNameLength);
            screen.Property(b => b.Mode).HasMaxLength(8);
            screen.Property(b => b.Issue).HasMaxLength(16);
            screen.HasOne<Station>().WithMany().HasForeignKey(b => b.StationId).OnDelete(DeleteBehavior.Restrict);
            screen.HasOne<AdBreakTemplate>().WithMany().HasForeignKey(b => b.TemplateId)
                .OnDelete(DeleteBehavior.Restrict);
            screen.HasOne<AudioAsset>().WithMany().HasForeignKey(b => b.OpeningJingleId)
                .OnDelete(DeleteBehavior.Restrict);
            screen.HasOne<AudioAsset>().WithMany().HasForeignKey(b => b.ClosingJingleId)
                .OnDelete(DeleteBehavior.Restrict);
            screen.HasOne<PlayoutItem>().WithMany().HasForeignKey(b => b.PlayoutItemId)
                .OnDelete(DeleteBehavior.Restrict);
            screen.HasMany(b => b.Placements).WithOne().HasForeignKey(p => p.AdBreakId)
                .OnDelete(DeleteBehavior.Cascade);
            screen.HasIndex(b => new { b.TemplateId, b.Date }).IsUnique();
            screen.HasIndex(b => new { b.StationId, b.DueAt });
        });

        modelBuilder.Entity<AdPlacement>(placement =>
        {
            placement.ToTable("ad_placement", table => table.HasCheckConstraint(
                "ck_ad_placement_status", "status IN ('planned', 'cancelled', 'aired', 'missed', 'made_good', 'excluded')"));
            placement.Property(p => p.Status).HasMaxLength(16);
            placement.HasOne<Campaign>().WithMany().HasForeignKey(p => p.CampaignId)
                .OnDelete(DeleteBehavior.Restrict);
            placement.HasOne<Spot>().WithMany().HasForeignKey(p => p.SpotId).OnDelete(DeleteBehavior.Restrict);
            placement.HasOne<AdPlacement>().WithMany().HasForeignKey(p => p.MakesGoodId)
                .OnDelete(DeleteBehavior.Restrict);
            placement.HasOne<AudioVersion>().WithMany().HasForeignKey(p => p.AudioVersionId)
                .OnDelete(DeleteBehavior.Restrict);
            // Une campagne passe une fois par écran au plus.
            placement.HasIndex(p => new { p.AdBreakId, p.CampaignId }).IsUnique();
        });

        modelBuilder.Entity<AdShortfall>(shortfall =>
        {
            shortfall.ToTable("ad_shortfall");
            shortfall.Property(s => s.Reasons).HasColumnType("jsonb");
            shortfall.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            shortfall.HasOne<Campaign>().WithMany().HasForeignKey(s => s.CampaignId).OnDelete(DeleteBehavior.Cascade);
            shortfall.HasIndex(s => s.CampaignId).IsUnique();
        });

        modelBuilder.Entity<AdSectorRule>(rule =>
        {
            rule.ToTable("ad_sector_rule");
            rule.Property(r => r.Sector).HasMaxLength(16);
            rule.Property(r => r.Mention).HasMaxLength(AdBreakRules.MaxMentionLength);
            rule.HasOne<Station>().WithMany().HasForeignKey(r => r.StationId).OnDelete(DeleteBehavior.Restrict);
            rule.HasMany(r => r.Windows).WithOne().HasForeignKey(w => w.RuleId).OnDelete(DeleteBehavior.Cascade);
            rule.HasIndex(r => new { r.StationId, r.Sector }).IsUnique();
        });

        modelBuilder.Entity<AdForbiddenWindow>(window => window.ToTable("ad_forbidden_window"));
    }

    private static void ConfigureSegments(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Segment>(segment =>
        {
            segment.ToTable("segment", table =>
            {
                table.HasCheckConstraint(
                    "ck_segment_status", "status IN ('submitted', 'approved', 'scheduled', 'rejected', 'withdrawn', 'expired')");
                table.HasCheckConstraint("ck_segment_mode", "mode IN ('soft', 'strict')");
                table.HasCheckConstraint("ck_segment_window", "window_end >= due_at");
            });
            segment.Property(s => s.Title).HasMaxLength(AudioRules.MaxTitleLength);
            segment.Property(s => s.Intro).HasMaxLength(SegmentRules.MaxIntroLength);
            segment.Property(s => s.RejectionReason).HasMaxLength(SegmentRules.MaxReasonLength);
            segment.Property(s => s.Mode).HasMaxLength(16);
            segment.Property(s => s.Status).HasMaxLength(16);
            segment.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            segment.HasOne<Show>().WithMany().HasForeignKey(s => s.ShowId).OnDelete(DeleteBehavior.Restrict);
            segment.HasOne<AppUser>().WithMany().HasForeignKey(s => s.AuthorId).OnDelete(DeleteBehavior.Restrict);
            segment.HasOne<AudioAsset>().WithMany().HasForeignKey(s => s.AudioAssetId)
                .OnDelete(DeleteBehavior.Restrict);
            segment.HasOne<AudioVersion>().WithMany().HasForeignKey(s => s.ApprovedVersionId)
                .OnDelete(DeleteBehavior.Restrict);
            segment.HasOne<SegmentSlot>().WithMany().HasForeignKey(s => s.SlotId).OnDelete(DeleteBehavior.Restrict);
            segment.HasOne<PlayoutItem>().WithMany().HasForeignKey(s => s.PlayoutItemId)
                .OnDelete(DeleteBehavior.Restrict);
            segment.HasIndex(s => new { s.StationId, s.DueAt });
            segment.HasQueryFilter(s => s.DeletedAt == null);
        });

        modelBuilder.Entity<SegmentSlot>(slot =>
        {
            slot.ToTable("segment_slot", table =>
            {
                table.HasCheckConstraint("ck_segment_slot_mode", "mode IN ('soft', 'strict')");
                table.HasCheckConstraint("ck_segment_slot_days", "days BETWEEN 1 AND 127");
            });
            slot.Property(s => s.Mode).HasMaxLength(16);
            slot.HasOne<AudioVersion>().WithMany().HasForeignKey(s => s.FallbackVersionId)
                .OnDelete(DeleteBehavior.Restrict);
            slot.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            slot.HasOne<Show>().WithMany().HasForeignKey(s => s.ShowId).OnDelete(DeleteBehavior.Restrict);
            slot.HasQueryFilter(s => s.DeletedAt == null);
        });

        modelBuilder.Entity<SlotOccurrence>(occurrence =>
        {
            occurrence.ToTable("slot_occurrence");
            occurrence.HasOne<Station>().WithMany().HasForeignKey(o => o.StationId)
                .OnDelete(DeleteBehavior.Restrict);
            occurrence.HasOne<SegmentSlot>().WithMany().HasForeignKey(o => o.SlotId)
                .OnDelete(DeleteBehavior.Cascade);
            occurrence.HasOne<PlayoutItem>().WithMany().HasForeignKey(o => o.FallbackItemId)
                .OnDelete(DeleteBehavior.SetNull);
            occurrence.HasIndex(o => new { o.SlotId, o.DueAt }).IsUnique();
        });

        modelBuilder.Entity<ShowMemberPolicy>(policy =>
        {
            policy.ToTable("show_member_policy", table => table.HasCheckConstraint(
                "ck_show_member_policy_mode", "review_mode IN ('direct', 'review')"));
            policy.Property(p => p.ReviewMode).HasMaxLength(16);
            policy.HasOne<Station>().WithMany().HasForeignKey(p => p.StationId).OnDelete(DeleteBehavior.Restrict);
            policy.HasOne<Show>().WithMany().HasForeignKey(p => p.ShowId).OnDelete(DeleteBehavior.Cascade);
            policy.HasOne<AppUser>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
            policy.HasIndex(p => new { p.ShowId, p.UserId }).IsUnique();
        });
    }

    private static void ConfigureSchedule(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ScheduleVersion>(version =>
        {
            version.ToTable("schedule_version", table => table.HasCheckConstraint(
                "ck_schedule_version_status",
                """
                (status = 'draft' AND number IS NULL AND published_at IS NULL)
                OR (status = 'published' AND number IS NOT NULL AND published_at IS NOT NULL)
                """));
            version.Property(v => v.Status).HasMaxLength(16);
            version.HasOne<Station>().WithMany().HasForeignKey(v => v.StationId).OnDelete(DeleteBehavior.Restrict);
            version.HasOne<AppUser>().WithMany().HasForeignKey(v => v.AuthorId).OnDelete(DeleteBehavior.Restrict);
            version.HasMany(v => v.Slots).WithOne().HasForeignKey(s => s.VersionId).OnDelete(DeleteBehavior.Cascade);
            version.HasMany(v => v.Exceptions).WithOne().HasForeignKey(e => e.VersionId)
                .OnDelete(DeleteBehavior.Cascade);

            // Un seul brouillon à la fois par station.
            version.HasIndex(v => v.StationId).IsUnique().HasFilter("status = 'draft' AND deleted_at IS NULL");
            version.HasIndex(v => new { v.StationId, v.Number }).IsUnique();
            version.HasQueryFilter(v => v.DeletedAt == null);
        });

        modelBuilder.Entity<TemplateSlot>(slot =>
        {
            slot.ToTable("template_slot", table =>
            {
                table.HasCheckConstraint("ck_template_slot_kind", "kind IN ('live', 'recorded', 'music')");
                table.HasCheckConstraint("ck_template_slot_day", "day BETWEEN 0 AND 6");
                table.HasCheckConstraint("ck_template_slot_duration", "duration_minutes BETWEEN 5 AND 1440");
                table.HasCheckConstraint("ck_template_slot_show", "show_id IS NOT NULL OR kind = 'music'");
                table.HasCheckConstraint("ck_template_slot_clock", "clock_id IS NULL OR kind = 'music'");
            });
            slot.Property(s => s.Kind).HasMaxLength(16);
            slot.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            slot.HasOne<Show>().WithMany().HasForeignKey(s => s.ShowId).OnDelete(DeleteBehavior.Restrict);
            slot.HasOne<MusicClock>().WithMany().HasForeignKey(s => s.ClockId).OnDelete(DeleteBehavior.Restrict);
            slot.HasIndex(s => new { s.VersionId, s.Key }).IsUnique();
        });

        modelBuilder.Entity<ScheduleException>(exception =>
        {
            exception.ToTable("schedule_exception", table =>
            {
                table.HasCheckConstraint("ck_schedule_exception_kind", "kind IN ('live', 'recorded', 'music')");
                table.HasCheckConstraint(
                    "ck_schedule_exception_clock", "clock_id IS NULL OR (kind IS NOT NULL AND kind = 'music')");
                table.HasCheckConstraint(
                    "ck_schedule_exception_duration", "duration_minutes BETWEEN 5 AND 1440");
                table.HasCheckConstraint(
                    "ck_schedule_exception_action",
                    """
                    (action = 'cancel' AND slot_key IS NOT NULL AND time IS NULL AND duration_minutes IS NULL
                        AND kind IS NULL AND show_id IS NULL)
                    OR (((action = 'replace' AND slot_key IS NOT NULL) OR (action = 'add' AND slot_key IS NULL))
                        AND time IS NOT NULL AND duration_minutes IS NOT NULL AND kind IS NOT NULL
                        AND (show_id IS NOT NULL OR kind = 'music'))
                    """);
            });
            exception.Property(e => e.Action).HasMaxLength(16);
            exception.Property(e => e.Kind).HasMaxLength(16);
            exception.HasOne<Station>().WithMany().HasForeignKey(e => e.StationId).OnDelete(DeleteBehavior.Restrict);
            exception.HasOne<Show>().WithMany().HasForeignKey(e => e.ShowId).OnDelete(DeleteBehavior.Restrict);
            exception.HasOne<MusicClock>().WithMany().HasForeignKey(e => e.ClockId).OnDelete(DeleteBehavior.Restrict);
            exception.HasIndex(e => new { e.VersionId, e.Key }).IsUnique();

            // Un ajout n'a pas de créneau visé : PostgreSQL ne compare pas les valeurs nulles.
            exception.HasIndex(e => new { e.VersionId, e.Date, e.SlotKey }).IsUnique();
        });
    }

    private static void ConfigureRundowns(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Rundown>(rundown =>
        {
            rundown.ToTable("rundown", table => table.HasCheckConstraint(
                "ck_rundown_duration", "duration_minutes BETWEEN 5 AND 1440"));
            rundown.HasOne<Station>().WithMany().HasForeignKey(r => r.StationId).OnDelete(DeleteBehavior.Restrict);
            rundown.HasOne<Show>().WithMany().HasForeignKey(r => r.ShowId).OnDelete(DeleteBehavior.Restrict);
            rundown.HasMany(r => r.Items).WithOne().HasForeignKey(i => i.RundownId).OnDelete(DeleteBehavior.Cascade);
            rundown.HasIndex(r => new { r.StationId, r.Date, r.BlockKey, r.ShowId }).IsUnique();
            rundown.HasQueryFilter(r => r.DeletedAt == null);
        });

        modelBuilder.Entity<RundownItem>(item =>
        {
            item.ToTable("rundown_item", table =>
            {
                table.HasCheckConstraint(
                    "ck_rundown_item_type", "type IN ('sound', 'mic', 'title', 'ad_break', 'note')");
                table.HasCheckConstraint("ck_rundown_item_duration", "duration_seconds >= 0");
                table.HasCheckConstraint(
                    "ck_rundown_item_screen", "(type = 'ad_break') = (playout_item_id IS NOT NULL)");
            });
            item.Property(i => i.Type).HasMaxLength(16);
            item.Property(i => i.Label).HasMaxLength(RundownRules.MaxNoteLength);
            item.Property(i => i.Artist).HasMaxLength(RundownRules.MaxLabelLength);
            item.HasOne<Station>().WithMany().HasForeignKey(i => i.StationId).OnDelete(DeleteBehavior.Restrict);
            item.HasOne<AudioAsset>().WithMany().HasForeignKey(i => i.AudioAssetId).OnDelete(DeleteBehavior.Restrict);
            item.HasOne<PlayoutItem>().WithMany().HasForeignKey(i => i.PlayoutItemId)
                .OnDelete(DeleteBehavior.Cascade);
            item.HasOne<AppUser>().WithMany().HasForeignKey(i => i.LockedById).OnDelete(DeleteBehavior.SetNull);
            item.HasIndex(i => new { i.RundownId, i.Position });

            // Un écran n'apparaît qu'une fois par conducteur.
            item.HasIndex(i => new { i.RundownId, i.PlayoutItemId }).IsUnique();
            item.HasQueryFilter(i => i.DeletedAt == null);
        });
    }

    private static void ConfigurePlayout(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VoiceTrack>(voice =>
        {
            voice.ToTable("voice_track", table =>
            {
                table.HasCheckConstraint(
                    "ck_voice_track_chain", "(previous_track_id IS NULL) = (next_track_id IS NULL)");
                table.HasCheckConstraint(
                    "ck_voice_track_mix",
                    "num_nulls(voice_lead_ms, next_lead_ms, music_duck_db) = 3 OR (previous_track_id IS NOT NULL "
                    + "AND num_nulls(voice_lead_ms, next_lead_ms, music_duck_db) = 0 "
                    + "AND voice_lead_ms >= 0 AND next_lead_ms >= 0 AND music_duck_db BETWEEN -24 AND 0)");
            });
            voice.Ignore(v => v.Mix);
            voice.Property(v => v.Title).HasMaxLength(PlayoutRules.MaxLabelLength);
            voice.HasIndex(v => new { v.StationId, v.ValidTo });
            voice.HasIndex(v => v.AudioAssetId);
            voice.HasOne<Track>().WithMany().HasForeignKey(v => v.PreviousTrackId).OnDelete(DeleteBehavior.Restrict);
            voice.HasOne<Track>().WithMany().HasForeignKey(v => v.NextTrackId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PlayoutItem>(item =>
        {
            item.ToTable("playout_item", table =>
            {
                table.HasCheckConstraint(
                    "ck_playout_item_source", "source IN ('segment', 'ad_break', 'clock', 'fallback', 'voice_track', 'show')");
                table.HasCheckConstraint("ck_playout_item_mode", "mode IN ('soft', 'strict')");
                table.HasCheckConstraint(
                    "ck_playout_item_status",
                    "status IN ('planned', 'synced', 'aired', 'partial', 'missed', 'cancelled')");
                table.HasCheckConstraint("ck_playout_item_window", "window_end >= due_at");
            });
            item.Property(i => i.Source).HasMaxLength(16);
            item.Property(i => i.Label).HasMaxLength(PlayoutRules.MaxLabelLength);
            item.Property(i => i.Mode).HasMaxLength(16);
            item.Property(i => i.Status).HasMaxLength(16);
            item.Property(i => i.Issue).HasMaxLength(64);
            item.Ignore(i => i.Duration);
            item.HasOne<Station>().WithMany().HasForeignKey(i => i.StationId).OnDelete(DeleteBehavior.Restrict);
            item.HasMany(i => i.Media).WithOne().HasForeignKey(m => m.ItemId).OnDelete(DeleteBehavior.Cascade);
            item.HasOne<VoiceTrack>().WithMany().HasForeignKey(i => i.VoiceTrackId).OnDelete(DeleteBehavior.Restrict);
            item.HasIndex(i => new { i.VoiceTrackId, i.DueAt }).IsUnique();
            item.HasOne<PreparedShow>().WithMany().HasForeignKey(i => i.PreparedShowId)
                .OnDelete(DeleteBehavior.SetNull);
            item.HasIndex(i => i.PreparedShowId).IsUnique().HasFilter("status <> 'cancelled'");
            item.HasOne<Recording>().WithMany().HasForeignKey(i => i.RecordingId).OnDelete(DeleteBehavior.SetNull);
            item.HasIndex(i => i.RecordingId).IsUnique().HasFilter("status <> 'cancelled'");
            item.Ignore(i => i.IsRecorded);
            item.Property(i => i.Airing).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web),
                text => JsonSerializer.Deserialize<AiringPlan>(text, JsonSerializerOptions.Web),
                new ValueComparer<AiringPlan?>(
                    (left, right) => AiringPlan.IsSame(left, right),
                    value => JsonSerializer.Serialize(value, JsonSerializerOptions.Web)
                        .GetHashCode(StringComparison.Ordinal),
                    value => value));
            item.HasIndex(i => new { i.StationId, i.DueAt });
            item.HasIndex(i => new { i.StationId, i.Status });
        });

        modelBuilder.Entity<PlayoutItemMedia>(media =>
        {
            media.ToTable("playout_item_media", table =>
            {
                table.HasCheckConstraint("ck_playout_item_media_duration", "duration_ms > 0");
                table.HasCheckConstraint(
                    "ck_playout_item_media_status", "status IN ('aired', 'partial', 'missed', 'cancelled')");
                table.HasCheckConstraint(
                    "ck_playout_item_media_mix",
                    "num_nulls(voice_lead_ms, next_lead_ms, music_duck_db) = 3 OR (audio_version_id IS NOT NULL "
                    + "AND num_nulls(voice_lead_ms, next_lead_ms, music_duck_db) = 0 "
                    + "AND voice_lead_ms >= 0 AND next_lead_ms >= 0 AND music_duck_db BETWEEN -24 AND 0)");
            });
            media.Ignore(m => m.Mix);
            media.Property(m => m.MediaRef).HasMaxLength(PlayoutRules.MaxMediaRefLength);
            media.Property(m => m.Title).HasMaxLength(PlayoutRules.MaxTitleLength);
            media.Property(m => m.Artist).HasMaxLength(PlayoutRules.MaxTitleLength);
            media.Property(m => m.Status).HasMaxLength(16);
            media.HasIndex(m => new { m.ItemId, m.Position }).IsUnique();
            media.HasOne<AudioVersion>().WithMany().HasForeignKey(m => m.AudioVersionId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PlayoutState>(state =>
        {
            state.ToTable("playout_state");
            state.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            state.HasIndex(s => s.StationId).IsUnique();
        });

        modelBuilder.Entity<LiveSession>(session =>
        {
            session.ToTable("live_session", table =>
            {
                table.HasCheckConstraint("ck_live_session_source", "source IN ('studio', 'azuracast')");
                table.HasCheckConstraint("ck_live_session_order", "ended_at >= started_at");
            });
            session.Property(s => s.Source).HasMaxLength(16);
            session.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            session.HasIndex(s => new { s.StationId, s.StartedAt });

            // Une seule prise d'antenne ouverte à la fois par station.
            session.HasIndex(s => s.StationId).IsUnique().HasFilter("ended_at IS NULL");
        });

        modelBuilder.Entity<StudioAlert>(alert =>
        {
            alert.ToTable("studio_alert", table => table.HasCheckConstraint(
                "ck_studio_alert_change", "change IN ('added', 'replaced', 'withdrawn')"));
            alert.Property(a => a.Change).HasMaxLength(16);
            alert.Property(a => a.Label).HasMaxLength(PlayoutRules.MaxLabelLength);
            alert.HasOne<Station>().WithMany().HasForeignKey(a => a.StationId).OnDelete(DeleteBehavior.Restrict);
            alert.HasOne<PlayoutItem>().WithMany().HasForeignKey(a => a.PlayoutItemId)
                .OnDelete(DeleteBehavior.Cascade);
            alert.HasIndex(a => new { a.StationId, a.WindowEnd });
            alert.HasIndex(a => a.SegmentId);
        });

        modelBuilder.Entity<AirEvent>(airEvent =>
        {
            airEvent.ToTable("air_event", table => table.HasCheckConstraint("ck_air_event_type", "type IN ('marker')"));
            airEvent.Property(e => e.Type).HasMaxLength(16);
            airEvent.Property(e => e.Label).HasMaxLength(AirEvent.MaxLabelLength);
            airEvent.Property(e => e.DeviceName).HasMaxLength(100);
            airEvent.HasOne<Station>().WithMany().HasForeignKey(e => e.StationId).OnDelete(DeleteBehavior.Restrict);
            airEvent.HasIndex(e => new { e.StationId, e.EventId }).IsUnique();
            airEvent.HasIndex(e => new { e.StationId, e.At });
        });

        modelBuilder.Entity<StudioSpan>(span =>
        {
            span.ToTable("studio_span", table => table.HasCheckConstraint(
                "ck_studio_span_order", "ended_at >= started_at"));
            span.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            span.HasIndex(s => new { s.StationId, s.EndedAt });
        });

        modelBuilder.Entity<ShowReport>(report =>
        {
            report.ToTable("show_report");
            report.HasOne<Station>().WithMany().HasForeignKey(r => r.StationId).OnDelete(DeleteBehavior.Restrict);
            report.HasOne<Show>().WithMany().HasForeignKey(r => r.ShowId).OnDelete(DeleteBehavior.Restrict);
            report.HasIndex(r => new { r.StationId, r.Date, r.BlockKey }).IsUnique();
        });

        modelBuilder.Entity<LiveSignal>(signal =>
        {
            signal.ToTable("live_signal", table => table.HasCheckConstraint(
                "ck_live_signal_source", "source IN ('studio', 'azuracast')"));
            signal.Property(s => s.Source).HasMaxLength(16);
            signal.Property(s => s.Title).HasMaxLength(Play.MaxTextLength);
            signal.Property(s => s.Artist).HasMaxLength(Play.MaxTextLength);
            signal.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            signal.HasIndex(s => new { s.StationId, s.Source }).IsUnique();
        });
    }

    private static void ConfigureArchive(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ArchiveHour>(hour =>
        {
            hour.ToTable("archive_hour");
            hour.Property(h => h.Sha256).HasMaxLength(64);
            hour.Ignore(h => h.EndedAt);
            hour.HasOne<Station>().WithMany().HasForeignKey(h => h.StationId).OnDelete(DeleteBehavior.Restrict);
            hour.HasIndex(h => new { h.StationId, h.StartedAt }).IsUnique();
        });

        modelBuilder.Entity<ArchiveGap>(gap =>
        {
            gap.ToTable("archive_gap", table => table.HasCheckConstraint(
                "ck_archive_gap_cause", "cause IN ('stream', 'fallback', 'stopped', 'disk', 'format')"));
            gap.Property(g => g.Cause).HasMaxLength(16);
            gap.HasOne<Station>().WithMany().HasForeignKey(g => g.StationId).OnDelete(DeleteBehavior.Restrict);
            gap.HasIndex(g => new { g.StationId, g.StartedAt });
        });
    }

    private static void ConfigureDevices(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Device>(device =>
        {
            device.ToTable("device", table => table.HasCheckConstraint(
                "ck_device_kind", "kind IN ('antenna_live', 'encoder')"));
            device.Property(d => d.Name).HasMaxLength(DeviceRegistry.MaxNameLength);
            device.Property(d => d.Version).HasMaxLength(DeviceRegistry.MaxVersionLength);
            device.Property(d => d.Kind).HasMaxLength(16).HasConversion(
                kind => kind == DeviceKind.AntennaLive ? "antenna_live" : "encoder",
                name => name == "antenna_live" ? DeviceKind.AntennaLive : DeviceKind.Encoder);
            device.HasOne<Station>().WithMany().HasForeignKey(d => d.StationId).OnDelete(DeleteBehavior.Restrict);
            device.HasIndex(d => d.CodeHash).IsUnique();
            device.HasIndex(d => d.TokenHash).IsUnique();
        });

        modelBuilder.Entity<ComponentState>(state =>
        {
            state.ToTable("component_state", table => table.HasCheckConstraint(
                "ck_component_state_status", "status IN ('ok', 'down', 'offline')"));
            state.Property(s => s.Component).HasMaxLength(16);
            state.Property(s => s.Status).HasMaxLength(16);
            state.Property(s => s.Reason).HasMaxLength(32);
            state.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            state.HasIndex(s => new { s.StationId, s.Component }).IsUnique();
        });

        modelBuilder.Entity<EncoderState>(state =>
        {
            state.ToTable("encoder_state");
            state.Property(s => s.Version).HasMaxLength(DeviceRegistry.MaxVersionLength);
            state.HasOne<Station>().WithMany().HasForeignKey(s => s.StationId).OnDelete(DeleteBehavior.Restrict);
            state.HasOne<Device>().WithMany().HasForeignKey(s => s.DeviceId).OnDelete(DeleteBehavior.Cascade);
            state.HasIndex(s => s.DeviceId).IsUnique();
        });
    }

    /// <summary>
    /// Un changement qui touche la publicité demande un nouveau placement, dans la même transaction. Fait ici, et
    /// non dans chaque route : aucune modification ne peut l'oublier.
    /// </summary>
    private void RequestPlacement()
    {
        if (ChangeTracker.Entries().Any(PlaceAds.IsInput))
        {
            Jobs.Add(PlaceAds.Request(timeProvider.GetUtcNow()));
        }
    }

    private void StampEntities()
    {
        var now = timeProvider.GetUtcNow();
        foreach (var entry in ChangeTracker.Entries<Entity>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt = now;
                entry.Entity.UpdatedAt = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }
    }
}
