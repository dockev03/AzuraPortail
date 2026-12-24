using System.Text.Json;
using AzuraPortail.Core;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>
/// Placement automatique (PUB-04) : tient à jour les écrans des 28 jours à venir et leurs spots. N'écrit que les
/// différences : rejoué, il ne change rien.
/// </summary>
public sealed class PlaceAds(PortalDbContext db, AdRuleBook rules, TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "ad.place";

    public static readonly TimeOnly Time = new(4, 5);

    /// <summary>Demande de calcul, sans clé anti-doublon : le calcul efface lui-même les demandes qu'il couvre.</summary>
    internal static Job Request(DateTimeOffset now) => new()
    {
        Type = Type,
        Payload = "{}",
        RunAt = now,
        MaxAttempts = JobQueue.DefaultMaxAttempts,
    };

    /// <summary>Vrai si cette écriture peut changer le placement. Une campagne ou un spot nouveau attend sa validation.</summary>
    internal static bool IsInput(EntityEntry entry) => entry.Entity switch
    {
        Campaign or Spot => entry.State == EntityState.Modified,
        Advertiser => IsChanged(entry, nameof(Advertiser.Sector)),
        AdBreakTemplate or AdSectorRule => entry.State is EntityState.Added or EntityState.Modified,
        AdForbiddenWindow => entry.State is EntityState.Added or EntityState.Deleted,
        AudioAsset { Kind: AudioKind.Spot or AudioKind.Jingle } => IsChanged(
            entry, nameof(AudioAsset.Status), nameof(AudioAsset.DurationMs), nameof(AudioAsset.DeletedAt)),
        Station => IsChanged(entry, nameof(Station.TimeZone)),
        _ => false,
    };

    private static bool IsChanged(EntityEntry entry, params string[] properties) =>
        entry.State == EntityState.Modified && properties.Any(p => entry.Property(p).IsModified);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('ad_place'))", cancellationToken);

        // Avant toute lecture : une demande visible ici porte sur des données que ce calcul va lire.
        await db.Jobs
            .Where(j => j.Type == Type && j.Id != job.Id && j.Status == JobStatus.Pending && j.DedupKey == null)
            .ExecuteDeleteAsync(cancellationToken);

        var station = await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt).FirstOrDefaultAsync(cancellationToken);
        if (station is not null && StationClock.TryCreate(station.TimeZone, timeProvider) is { } clock)
        {
            await PlaceAsync(station.Id, clock, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task PlaceAsync(Guid stationId, StationClock clock, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var frozenUntil = now + PlacementEngine.Freeze;
        var today = clock.Today;
        var until = today.AddDays(PlacementEngine.HorizonDays - 1);
        var forbidden = (await rules.AllAsync(cancellationToken)).ToDictionary(r => r.Sector, r => r.Forbidden);
        var campaigns = await LoadCampaignsAsync(stationId, today, cancellationToken);

        // Les écrans d'avant-hier au plus tôt : assez pour savoir ce qui est déjà passé aujourd'hui.
        var saved = await db.AdBreaks.Include(b => b.Placements)
            .Where(b => b.StationId == stationId && b.DueAt > now.AddDays(-2))
            .ToListAsync(cancellationToken);
        var frozen = saved.Where(b => b.DueAt > now && b.DueAt < frozenUntil).ToList();
        Withdraw(frozen, campaigns, forbidden, clock);
        await db.SaveChangesAsync(cancellationToken);

        var already = await db.AdPlacements
            .Where(p => p.Status == AdPlacementStatus.Planned
                && db.AdBreaks.Any(b => b.Id == p.AdBreakId && b.StationId == stationId && b.DueAt < frozenUntil))
            .GroupBy(p => p.CampaignId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        campaigns = [.. campaigns.Select(c => c with { AlreadyPlaced = already.GetValueOrDefault(c.Id) })];

        var templates = await AdScreenList.LoadAsync(db, cancellationToken);
        // Un écran passe une fois par date : passé ou gelé, son occurrence ne se refait pas à une autre heure.
        var settled = saved.Where(b => b.DueAt < frozenUntil).Select(b => (b.TemplateId, b.Date)).ToHashSet();
        var last = campaigns.Select(c => c.EndDate).Append(until).Max();
        var breaks = WithOverlaps(
        [
            .. frozen.Select(b => Frozen(b, campaigns, clock)),
            .. templates.SelectMany(t => Upcoming(t, frozenUntil, last, clock))
                .Where(b => !settled.Contains((b.TemplateId, b.Date))),
        ]);

        var result = PlacementEngine.Run(new(today, until, breaks, campaigns, forbidden), clock);
        Write(stationId, saved.Where(b => b.DueAt >= frozenUntil), templates,
            breaks.Where(b => !b.IsFrozen && b.Date <= until), result.Placed);
        await WriteShortfallsAsync(stationId, result.Shortfalls, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Campagnes validées et pas finies, avec leurs seuls spots validés.</summary>
    private async Task<List<PlacementCampaign>> LoadCampaignsAsync(
        Guid stationId, DateOnly today, CancellationToken cancellationToken)
    {
        var campaigns = await db.Campaigns.AsNoTracking().Include(c => c.Windows)
            .Where(c => c.StationId == stationId && c.Status == CampaignStatus.Approved && c.EndDate >= today)
            .ToListAsync(cancellationToken);
        var ids = campaigns.Select(c => c.Id).ToList();
        var advertiserIds = campaigns.Select(c => c.AdvertiserId).Distinct().ToList();
        var sectors = await db.Advertisers.Where(a => advertiserIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Sector, cancellationToken);
        var spots = (await db.Spots.AsNoTracking()
                .Where(s => ids.Contains(s.CampaignId) && s.Status == SpotStatus.Approved)
                .Join(db.AudioVersions.Where(v => v.DurationMs != null), s => s.ApprovedVersionId, v => v.Id,
                    (s, v) => new
                    {
                        s.CampaignId,
                        Spot = new PlacementSpot(s.Id, v.DurationMs!.Value, s.Weight, s.ValidFrom, s.ValidUntil),
                    })
                .ToListAsync(cancellationToken))
            .ToLookup(s => s.CampaignId, s => s.Spot);
        return [.. campaigns.Select(c => new PlacementCampaign(
            c.Id,
            c.AdvertiserId,
            sectors[c.AdvertiserId],
            c.StartDate,
            c.EndDate,
            c.PlannedAirings,
            c.Priority,
            [.. c.Windows.Select(w => new PlacementWindow(new DayWindow(w.Days, w.Start, w.End), w.Weight))],
            [.. spots[c.Id]]))];
    }

    /// <summary>Un écran gelé ne reçoit plus rien, mais ce qui n'a plus le droit de passer en sort.</summary>
    private static void Withdraw(
        IEnumerable<AdBreak> frozen,
        IReadOnlyList<PlacementCampaign> campaigns,
        IReadOnlyDictionary<string, IReadOnlyList<DayWindow>> forbidden,
        StationClock clock)
    {
        foreach (var screen in frozen)
        {
            foreach (var placement in screen.Placements)
            {
                var allowed = campaigns.FirstOrDefault(c => c.Id == placement.CampaignId) is { } campaign
                    && screen.Date >= campaign.StartDate && screen.Date <= campaign.EndDate
                    && campaign.Spots.Any(s => s.Id == placement.SpotId && s.IsValidOn(screen.Date))
                    && !AdBreakRules.IsForbidden(forbidden[campaign.Sector], screen.DueAt,
                        screen.WindowEnd - screen.DueAt, TimeSpan.FromSeconds(screen.MaxSeconds), clock);
                if (!allowed)
                {
                    placement.Status = AdPlacementStatus.Cancelled;
                }
            }
        }
    }

    private static PlacementBreak Frozen(
        AdBreak screen, IReadOnlyList<PlacementCampaign> campaigns, StationClock clock)
    {
        var kept = screen.Placements.Where(p => p.Status == AdPlacementStatus.Planned)
            .Join(campaigns, p => p.CampaignId, c => c.Id,
                (p, c) => new KeptPlacement(c.Id, c.AdvertiserId, c.Sector, p.DurationMs))
            .ToList();
        return new(
            screen.TemplateId,
            screen.Date,
            TimeOnly.FromTimeSpan(clock.ToLocal(screen.DueAt).TimeOfDay),
            screen.DueAt,
            screen.WindowEnd - screen.DueAt,
            TimeSpan.FromSeconds(screen.MaxSeconds),
            screen.MaxSeconds * 1000L,
            screen.Issue,
            IsFrozen: true,
            kept);
    }

    private static IEnumerable<PlacementBreak> Upcoming(
        TemplateRoom screen, DateTimeOffset from, DateOnly last, StationClock clock)
    {
        var template = screen.Template;
        return new WeeklyRecurrence(
                Enum.GetValues<DayOfWeek>().Where(day => (template.Days & (1 << (int)day)) != 0),
                template.Time,
                validTo: last)
            .Occurrences(clock, from, clock.DayOf(last.AddDays(1)).EndUtc)
            .Select(o => new PlacementBreak(
                template.Id,
                o.Date,
                template.Time,
                o.Utc,
                TimeSpan.FromMinutes(template.ToleranceMinutes),
                TimeSpan.FromSeconds(template.MaxSeconds),
                screen.SpotRoomMs ?? 0,
                screen.SpotRoomMs is > 0 ? null : PlacementReason.Jingle));
    }

    /// <summary>
    /// Deux écrans séparés peuvent tomber au même instant quand une heure est sautée : le premier reste, les suivants
    /// sont écartés.
    /// </summary>
    private static List<PlacementBreak> WithOverlaps(IEnumerable<PlacementBreak> breaks)
    {
        var free = DateTimeOffset.MinValue;
        var checkedBreaks = new List<PlacementBreak>();
        foreach (var screen in breaks.OrderBy(b => b.DueAt).ThenBy(b => b.Time).ThenBy(b => b.TemplateId))
        {
            var overlaps = screen.DueAt < free && !screen.IsFrozen;
            checkedBreaks.Add(overlaps ? screen with { Issue = PlacementReason.Overlap } : screen);
            if (!overlaps)
            {
                free = screen.DueAt + screen.Maximum;
            }
        }

        return checkedBreaks;
    }

    private void Write(
        Guid stationId,
        IEnumerable<AdBreak> saved,
        IReadOnlyList<TemplateRoom> templates,
        IEnumerable<PlacementBreak> breaks,
        IReadOnlyList<PlacedSpot> placed)
    {
        var existing = saved.ToDictionary(b => (b.TemplateId, b.Date));
        var byTemplate = templates.ToDictionary(t => t.Template.Id, t => t.Template);
        var spots = placed.ToLookup(p => (p.TemplateId, p.Date));
        foreach (var wanted in breaks)
        {
            var template = byTemplate[wanted.TemplateId];
            var key = (wanted.TemplateId, wanted.Date);
            if (!existing.Remove(key, out var screen))
            {
                screen = new AdBreak
                {
                    StationId = stationId,
                    TemplateId = template.Id,
                    Date = wanted.Date,
                    Name = template.Name,
                    DueAt = wanted.DueAt,
                    WindowEnd = wanted.DueAt + wanted.Tolerance,
                    Mode = template.Mode,
                    MaxSeconds = template.MaxSeconds,
                    OpeningJingleId = template.OpeningJingleId,
                    ClosingJingleId = template.ClosingJingleId,
                    Issue = wanted.Issue,
                };
                db.AdBreaks.Add(screen);
            }

            screen.Name = template.Name;
            screen.DueAt = wanted.DueAt;
            screen.WindowEnd = wanted.DueAt + wanted.Tolerance;
            screen.Mode = template.Mode;
            screen.MaxSeconds = template.MaxSeconds;
            screen.OpeningJingleId = template.OpeningJingleId;
            screen.ClosingJingleId = template.ClosingJingleId;
            screen.Issue = wanted.Issue;
            WriteSpots(screen, spots[key]);
        }

        // Écran type retiré, désactivé ou qui ne passe plus ce jour-là.
        db.AdBreaks.RemoveRange(existing.Values);
    }

    private void WriteSpots(AdBreak screen, IEnumerable<PlacedSpot> wanted)
    {
        var existing = screen.Placements.ToDictionary(p => p.CampaignId);
        foreach (var spot in wanted)
        {
            if (existing.Remove(spot.CampaignId, out var placement))
            {
                placement.Position = spot.Position;
                placement.SpotId = spot.SpotId;
                placement.DurationMs = spot.DurationMs;
                placement.Status = AdPlacementStatus.Planned;
                continue;
            }

            db.AdPlacements.Add(new AdPlacement
            {
                AdBreakId = screen.Id,
                Position = spot.Position,
                CampaignId = spot.CampaignId,
                SpotId = spot.SpotId,
                DurationMs = spot.DurationMs,
            });
        }

        db.AdPlacements.RemoveRange(existing.Values);
    }

    private async Task WriteShortfallsAsync(
        Guid stationId, IReadOnlyList<PlacementShortfall> shortfalls, CancellationToken cancellationToken)
    {
        var existing = await db.AdShortfalls.Where(s => s.StationId == stationId)
            .ToDictionaryAsync(s => s.CampaignId, cancellationToken);
        foreach (var wanted in shortfalls)
        {
            var reasons = JsonSerializer.Serialize(wanted.Reasons);
            if (!existing.Remove(wanted.CampaignId, out var shortfall))
            {
                db.AdShortfalls.Add(new AdShortfall
                {
                    StationId = stationId,
                    CampaignId = wanted.CampaignId,
                    Missing = wanted.Missing,
                    Reasons = reasons,
                });
                continue;
            }

            shortfall.Missing = wanted.Missing;
            // PostgreSQL réécrit le JSON à sa façon : on compare le contenu, pas le texte.
            if (!JsonElement.DeepEquals(
                JsonElement.Parse(shortfall.Reasons), JsonElement.Parse(reasons)))
            {
                shortfall.Reasons = reasons;
            }
        }

        db.AdShortfalls.RemoveRange(existing.Values);
    }
}
