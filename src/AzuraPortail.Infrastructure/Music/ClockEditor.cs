using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Music;

public sealed record ForbiddenWindow(int Days, TimeOnly Start, TimeOnly End);

/// <summary>Heures types et écarts (MUS-03, MUS-04). Chaque changement demande une génération.</summary>
public sealed class ClockEditor(
    PortalDbContext db, AuditLog audit, ClockPlanner planner, TimeProvider timeProvider)
{
    public async Task<(string? Error, Guid Id)> CreateAsync(
        Guid stationId, string? name, IReadOnlyList<Guid>? categories, CancellationToken cancellationToken)
    {
        var (error, label, names) = await CheckAsync(null, name, categories, cancellationToken);
        if (error is not null)
        {
            return (error, default);
        }

        var clock = new MusicClock { StationId = stationId, Name = label };
        clock.Slots.AddRange(Slots(clock.Id, categories!));
        db.MusicClocks.Add(clock);
        audit.Add(stationId, AuditActions.ClockCreated, "clock", clock.Id, label, after: new { Name = label, Slots = names });
        await db.SaveChangesAsync(cancellationToken);
        return (null, clock.Id);
    }

    public async Task<string?> UpdateAsync(
        Guid id, string? name, IReadOnlyList<Guid>? categories, CancellationToken cancellationToken)
    {
        if (await db.MusicClocks.Include(c => c.Slots).SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
            is not { } clock)
        {
            return ClockErrors.NotFound;
        }

        var (error, label, names) = await CheckAsync(id, name, categories, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        var known = await NamesAsync(clock.Slots.Select(s => s.CategoryId).OfType<Guid>(), cancellationToken);
        audit.Add(
            clock.StationId, AuditActions.ClockUpdated, "clock", id, label,
            new
            {
                clock.Name,
                Slots = clock.Slots.OrderBy(s => s.Position)
                    .Select(s => s.CategoryId is { } category ? known.GetValueOrDefault(category) : null).ToList(),
            },
            new { Name = label, Slots = names });
        clock.Name = label;
        db.RemoveRange(clock.Slots);
        db.AddRange(Slots(id, categories!));
        await db.SaveChangesAsync(cancellationToken);
        await planner.RequestAsync(clock.StationId, cancellationToken);
        return null;
    }

    /// <summary>Refusé tant que la grille publiée ou son brouillon la cite.</summary>
    public async Task<string?> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await db.MusicClocks.SingleOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } clock)
        {
            return ClockErrors.NotFound;
        }

        if ((await UsedAsync(cancellationToken)).Contains(id))
        {
            return ClockErrors.InUse;
        }

        clock.DeletedAt = timeProvider.GetUtcNow();
        audit.Add(clock.StationId, AuditActions.ClockDeleted, "clock", id, clock.Name);
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>Heures types citées par la grille publiée ou par le brouillon.</summary>
    public async Task<HashSet<Guid>> UsedAsync(CancellationToken cancellationToken)
    {
        var published = await db.ScheduleVersions.Where(v => v.Status == ScheduleStatus.Published)
            .OrderByDescending(v => v.Number).Select(v => (Guid?)v.Id).FirstOrDefaultAsync(cancellationToken);
        var versions = db.ScheduleVersions.Where(v => v.Id == published || v.Status == ScheduleStatus.Draft);
        var ids = await versions.SelectMany(v => v.Slots).Select(s => s.ClockId)
            .Union(versions.SelectMany(v => v.Exceptions).Select(e => e.ClockId))
            .ToListAsync(cancellationToken);
        return [.. ids.OfType<Guid>()];
    }

    public async Task<string?> SaveRulesAsync(
        Guid stationId, int title, int artist, int album, CancellationToken cancellationToken)
    {
        if (!RotationRule.IsValid(title, artist, album))
        {
            return ClockErrors.Invalid;
        }

        var rule = await db.RotationRules.SingleOrDefaultAsync(r => r.StationId == stationId, cancellationToken);
        if (rule is null)
        {
            db.RotationRules.Add(rule = new() { StationId = stationId });
        }

        var before = Values(rule);
        (rule.TitleMinutes, rule.ArtistMinutes, rule.AlbumMinutes) = (title, artist, album);
        audit.Add(stationId, AuditActions.RotationRuleUpdated, "rotation_rule", rule.Id, string.Empty, before, Values(rule));
        await db.SaveChangesAsync(cancellationToken);
        await planner.RequestAsync(stationId, cancellationToken);
        return null;

        static object Values(RotationRule r) => new { r.TitleMinutes, r.ArtistMinutes, r.AlbumMinutes };
    }

    public async Task<string?> SaveCategoryRestAsync(Guid id, int? minutes, CancellationToken cancellationToken)
    {
        if (minutes is < 0 or > RotationRule.MaxTitleMinutes)
        {
            return ClockErrors.Invalid;
        }

        if (await db.MusicCategories.SingleOrDefaultAsync(c => c.Id == id, cancellationToken) is not { } category)
        {
            return ClockErrors.NotFound;
        }

        audit.Add(
            category.StationId, AuditActions.MusicCategoryRestChanged, "music_category", id, category.Name,
            new { category.TitleRestMinutes }, new { TitleRestMinutes = minutes });
        category.TitleRestMinutes = minutes;
        await db.SaveChangesAsync(cancellationToken);
        await planner.RequestAsync(category.StationId, cancellationToken);
        return null;
    }

    public async Task<string?> SaveForbiddenAsync(
        Guid trackId, IReadOnlyList<ForbiddenWindow>? windows, CancellationToken cancellationToken)
    {
        if (windows is null || windows.Count > TrackForbiddenWindow.MaxPerTrack
            || windows.Any(w => w is null || w.Days is < 1 or > QuotaSlot.AllDays))
        {
            return ClockErrors.Invalid;
        }

        if (await db.Tracks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == trackId, cancellationToken)
            is not { } track)
        {
            return ClockErrors.NotFound;
        }

        var old = await db.TrackForbiddenWindows.Where(w => w.TrackId == trackId).ToListAsync(cancellationToken);
        db.RemoveRange(old);
        db.AddRange(windows.Distinct().Select(w => new TrackForbiddenWindow
        {
            StationId = track.StationId,
            TrackId = trackId,
            Days = w.Days,
            Start = w.Start,
            End = w.End,
        }));
        audit.Add(
            track.StationId, AuditActions.TrackForbiddenChanged, "track", trackId, $"{track.Artist} - {track.Title}",
            old.Select(w => new { w.Days, w.Start, w.End }).ToList(), windows);
        await db.SaveChangesAsync(cancellationToken);
        await planner.RequestAsync(track.StationId, cancellationToken);
        return null;
    }

    private async Task<(string? Error, string Name, List<string> Categories)> CheckAsync(
        Guid? id, string? name, IReadOnlyList<Guid>? categories, CancellationToken cancellationToken)
    {
        if (name?.Trim() is not { Length: > 0 and <= MusicClock.MaxNameLength } label || label.Any(char.IsControl)
            || categories is not { Count: > 0 and <= MusicClock.MaxSlots })
        {
            return (ClockErrors.Invalid, string.Empty, []);
        }

        var known = await NamesAsync(categories, cancellationToken);
        if (!categories.All(known.ContainsKey))
        {
            return (ClockErrors.Invalid, string.Empty, []);
        }

#pragma warning disable CA1304, CA1311, CA1862 // Traduit en lower() par la base.
        return await db.MusicClocks.AnyAsync(
            c => c.Id != id && c.Name.ToLower() == label.ToLower(), cancellationToken)
#pragma warning restore CA1304, CA1311, CA1862
            ? (ClockErrors.NameTaken, string.Empty, [])
            : (null, label, [.. categories.Select(c => known[c])]);
    }

    private Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var wanted = ids.Distinct().ToList();
        return db.MusicCategories.Where(c => wanted.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
    }

    private static IEnumerable<MusicClockSlot> Slots(Guid clockId, IReadOnlyList<Guid> categories) =>
        categories.Select((category, position) => new MusicClockSlot
        {
            ClockId = clockId,
            Position = position,
            CategoryId = category,
        });
}
