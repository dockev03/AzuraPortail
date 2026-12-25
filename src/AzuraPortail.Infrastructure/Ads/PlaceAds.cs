using System.Text.Json;
using AzuraPortail.Core;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>
/// Placement automatique (PUB-04) : tient à jour les écrans des 28 jours à venir et leurs spots. N'écrit que les
/// différences : rejoué, il ne change rien.
/// </summary>
public sealed class PlaceAds(
    PortalDbContext db, AdRuleBook rules, AdNotifications notifications, TimeProvider timeProvider) : IJobHandler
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

    /// <summary>Une seule écriture des écrans à la fois : placement, envoi et jugement s'attendent.</summary>
    internal static Task LockAsync(PortalDbContext db, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext('ad_place'))", cancellationToken);

    private static bool IsChanged(EntityEntry entry, params string[] properties) =>
        entry.State == EntityState.Modified && properties.Any(p => entry.Property(p).IsModified);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(db, cancellationToken);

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

    /// <summary>Recalcule et enregistre. L'appelant tient la transaction et <see cref="LockAsync"/>.</summary>
    internal async Task<IReadOnlyList<RejectedSpot>> PlaceAsync(
        Guid stationId, StationClock clock, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var frozenUntil = await FrozenUntilAsync(stationId, now, cancellationToken);
        var today = clock.Today;
        var until = today.AddDays(PlacementEngine.HorizonDays - 1);
        var clearance = await AdClearance.LoadAsync(db, rules, stationId, clock, cancellationToken);

        // Les écrans d'avant-hier au plus tôt : assez pour savoir ce qui est déjà passé aujourd'hui.
        var saved = await db.AdBreaks.Include(b => b.Placements)
            .Where(b => b.StationId == stationId && b.DueAt > now.AddDays(-2))
            .ToListAsync(cancellationToken);
        var frozen = saved.Where(b => b.DueAt > now && b.DueAt < frozenUntil).ToList();
        // Un écran souple attend son tour jusqu'au bout de son retard toléré : on peut encore en retirer un spot.
        Withdraw(saved.Where(b => b.WindowEnd > now && b.DueAt < frozenUntil), clearance);
        await db.SaveChangesAsync(cancellationToken);

        var already = await db.AdPlacements
            .Where(p => (p.Status == AdPlacementStatus.Planned || p.Status == AdPlacementStatus.Aired)
                && db.AdBreaks.Any(b => b.Id == p.AdBreakId && b.StationId == stationId && b.DueAt < frozenUntil))
            .GroupBy(p => p.CampaignId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var missed = await MissedAsync(stationId, frozenUntil, clock, cancellationToken);
        List<PlacementCampaign> campaigns = [.. clearance.Campaigns.Where(c => c.EndDate >= today).Select(c => c with
        {
            AlreadyPlaced = already.GetValueOrDefault(c.Id),
            Missed = [.. missed[c.Id]],
        })];

        var templates = await AdScreenList.LoadAsync(db, cancellationToken);
        // Un écran passe une fois par date : passé ou gelé, son occurrence ne se refait pas à une autre heure.
        var settled = saved.Where(b => b.DueAt < frozenUntil).Select(b => (b.TemplateId, b.Date)).ToHashSet();
        var last = campaigns.Select(c => c.EndDate).Append(until).Max();
        var open = saved.Where(b => b.DueAt >= frozenUntil).ToDictionary(b => (b.TemplateId, b.Date));
        var breaks = WithOverlaps(
        [
            .. frozen.Select(b => Frozen(b, campaigns, clock)),
            .. templates.SelectMany(t => Upcoming(t, frozenUntil, last, clock))
                .Where(b => !settled.Contains((b.TemplateId, b.Date)))
                .Select(b => open.TryGetValue((b.TemplateId, b.Date), out var screen)
                    ? b with
                    {
                        Manual = ByHand(screen, missed),
                        Excluded = [.. screen.Placements.Where(p => p.Status == AdPlacementStatus.Excluded)
                            .Select(p => p.CampaignId)],
                    }
                    : b),
        ]);

        var result = PlacementEngine.Run(new(today, until, breaks, campaigns, clearance.Forbidden), clock);
        Write(stationId, saved.Where(b => b.DueAt >= frozenUntil), templates,
            breaks.Where(b => !b.IsFrozen && b.Date <= until), result.Placed,
            campaigns.SelectMany(c => c.Spots).ToDictionary(s => s.Id, s => s.VersionId), result.Rejected);
        await WriteShortfallsAsync(stationId, result.Shortfalls, cancellationToken);
        await AlertAsync(stationId, until, result.Shortfalls, missed, already, today, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return result.Rejected;
    }

    /// <summary>Passages à la main d'un écran pas encore gelé. Un manqué prouvé depuis n'est plus à rattraper.</summary>
    internal static List<ManualSpot> ByHand(AdBreak screen, ILookup<Guid, MissedAiring> missed) =>
        [.. screen.Placements.Where(p => p.ManualAt != null && p.Status == AdPlacementStatus.Planned)
            .OrderBy(p => p.ManualAt).ThenBy(p => p.Id)
            .Select(p => new ManualSpot(p.CampaignId, p.SpotId, p.ManualAt!.Value,
                missed[p.CampaignId].Any(m => m.Id == p.MakesGoodId) ? p.MakesGoodId : null))];

    /// <summary>
    /// Gel de 30 min. Studio muet : jusqu'au dernier écran qu'il détient, car il joue ce qu'il a déjà copié (ADR-46).
    /// </summary>
    internal async Task<DateTimeOffset> FrozenUntilAsync(
        Guid stationId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var usual = now + PlacementEngine.Freeze;
        if (await StudioHandover.HearsAsync(db, stationId, now, cancellationToken))
        {
            return usual;
        }

        var held = await db.PlayoutItems
            .Where(i => i.StationId == stationId && i.StudioHeldAt != null && i.WindowEnd > now)
            .MaxAsync(i => (DateTimeOffset?)i.DueAt, cancellationToken);
        return held is { } dueAt && dueAt >= usual ? dueAt.AddSeconds(1) : usual;
    }

    /// <summary>
    /// Manqués à rattraper, par campagne. Un rattrapage diffusé, ou attendu dans un écran passé ou gelé, suffit ; un
    /// rattrapage manqué remet l'original dans la liste.
    /// </summary>
    internal async Task<ILookup<Guid, MissedAiring>> MissedAsync(
        Guid stationId, DateTimeOffset frozenUntil, StationClock clock, CancellationToken cancellationToken) =>
        (await db.AdPlacements
            .Where(p => p.Status == AdPlacementStatus.Missed && p.MakesGoodId == null
                && !db.AdPlacements.Any(r => r.MakesGoodId == p.Id
                    && (r.Status == AdPlacementStatus.Aired || (r.Status == AdPlacementStatus.Planned
                        && db.AdBreaks.Any(b => b.Id == r.AdBreakId && b.DueAt < frozenUntil)))))
            .Join(db.AdBreaks.Where(b => b.StationId == stationId), p => p.AdBreakId, b => b.Id,
                (p, b) => new { p.Id, p.CampaignId, b.Date, b.DueAt })
            .OrderBy(p => p.DueAt).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken))
        .ToLookup(p => p.CampaignId, p => new MissedAiring(
            p.Id, p.Date, TimeOnly.FromTimeSpan(clock.ToLocal(p.DueAt).TimeOfDay)));

    /// <summary>
    /// Prévient le commercial des manqués qui n'auront pas de remplaçant dans la période, une fois chacun. Tant que
    /// la campagne dépasse les jours placés, une place peut encore s'ouvrir.
    /// </summary>
    private async Task AlertAsync(
        Guid stationId,
        DateOnly until,
        IReadOnlyList<PlacementShortfall> shortfalls,
        ILookup<Guid, MissedAiring> missed,
        Dictionary<Guid, int> already,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var lost = shortfalls.SelectMany(s => s.Unreplaced).ToHashSet();
        var ids = missed.Select(m => m.Key).ToList();
        var ending = await db.Campaigns
            .Where(c => c.StationId == stationId && ids.Contains(c.Id) && c.Status == CampaignStatus.Approved
                && c.EndDate <= until)
            .ToListAsync(cancellationToken);
        foreach (var campaign in ending)
        {
            // Déjà finie, le moteur ne la voit plus : tout ce qui lui manque est perdu.
            var unreplaced = (campaign.EndDate < today
                    ? missed[campaign.Id].Take(
                        Math.Max(0, campaign.PlannedAirings - already.GetValueOrDefault(campaign.Id)))
                    : missed[campaign.Id].Where(m => lost.Contains(m.Id)))
                .Select(m => m.Id).ToList();
            var toAlert = await db.AdPlacements
                .Where(p => unreplaced.Contains(p.Id) && p.AlertedAt == null)
                .ToListAsync(cancellationToken);
            if (toAlert.Count == 0)
            {
                continue;
            }

            toAlert.ForEach(p => p.AlertedAt = timeProvider.GetUtcNow());
            await notifications.UnreplacedAsync(campaign, toAlert.Count, cancellationToken);
        }
    }

    /// <summary>Un écran gelé ne reçoit plus rien, mais ce qui n'a plus le droit de passer en sort.</summary>
    private static void Withdraw(IEnumerable<AdBreak> frozen, AdClearance clearance)
    {
        foreach (var screen in frozen.Where(b => b.LockedAt is null))
        {
            foreach (var placement in screen.Placements.Where(p =>
                p.Status == AdPlacementStatus.Planned && !clearance.MayAir(screen, p)))
            {
                placement.Status = AdPlacementStatus.Cancelled;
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
        IReadOnlyList<PlacedSpot> placed,
        Dictionary<Guid, Guid> versions,
        IReadOnlyList<RejectedSpot> rejected)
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
            // Un spot à la main refusé sort de l'écran, mais reste visible « retiré ».
            foreach (var placement in screen.Placements.Where(p => p.ManualAt != null
                && rejected.Any(r => (r.TemplateId, r.Date, r.CampaignId) == (key.TemplateId, key.Date, p.CampaignId))))
            {
                placement.Status = AdPlacementStatus.Cancelled;
            }

            WriteSpots(screen, spots[key], versions);
        }

        // Écran type retiré, désactivé ou qui ne passe plus ce jour-là.
        db.AdBreaks.RemoveRange(existing.Values);
    }

    private void WriteSpots(AdBreak screen, IEnumerable<PlacedSpot> wanted, Dictionary<Guid, Guid> versions)
    {
        var existing = screen.Placements.ToDictionary(p => p.CampaignId);
        foreach (var spot in wanted)
        {
            if (existing.Remove(spot.CampaignId, out var placement))
            {
                if (placement.Status != AdPlacementStatus.Planned)
                {
                    placement.ManualAt = null; // Retiré puis repris par l'automate : il n'est plus à la main.
                }

                placement.Position = spot.Position;
                placement.SpotId = spot.SpotId;
                placement.DurationMs = spot.DurationMs;
                placement.AudioVersionId = versions[spot.SpotId];
                placement.MakesGoodId = spot.MakesGoodId;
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
                AudioVersionId = versions[spot.SpotId],
                MakesGoodId = spot.MakesGoodId,
            });
        }

        // Les retraits à la main, voulus ou subis, gardent leur ligne.
        db.AdPlacements.RemoveRange(
            existing.Values.Where(p => p.ManualAt == null && p.Status != AdPlacementStatus.Excluded));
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
