using AzuraPortail.Core;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Rundowns;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Schedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AzuraPortail.Infrastructure.Rundowns;

/// <summary>Un créneau d'émission dont on peut préparer le conducteur.</summary>
/// <param name="Orphan">Le conducteur existe, mais son créneau n'est plus dans la grille publiée.</param>
public sealed record RundownSlot(
    DateOnly Date,
    Guid BlockKey,
    Guid ShowId,
    string Kind,
    DateTimeOffset Start,
    DateTimeOffset End,
    bool Prepared,
    bool Orphan,
    Guid? RundownId = null);

/// <summary>Une ligne et ses heures, en heure de la station.</summary>
/// <param name="Id">Identifiant de l'écran du plan tant que la ligne n'est pas enregistrée.</param>
public sealed record RundownLine(
    Guid Id,
    string Type,
    string Label,
    string? Artist,
    int DurationSeconds,
    TimeOnly? FixedTime,
    bool ToCut,
    Guid? AudioAssetId,
    int Version,
    Guid? LockedById,
    string? LockedBy,
    DateTimeOffset Start,
    DateTimeOffset End,
    int? DriftSeconds,
    bool TooLate,
    DateTimeOffset? LatestStart,
    Guid? PlayoutItemId,
    DateTimeOffset? FixedAt);

public sealed record RundownSheet(
    RundownSlot Slot, IReadOnlyList<RundownLine> Lines, DateTimeOffset ComputedEnd, int DriftSeconds);

public sealed record RundownSound(Guid Id, string Title, int DurationSeconds, string Kind);

/// <summary>Ce qu'une personne saisit sur une ligne.</summary>
public sealed record LineContent(
    string Type,
    string? Label = null,
    string? Artist = null,
    int DurationSeconds = 0,
    TimeOnly? FixedTime = null,
    bool ToCut = false,
    Guid? AudioAssetId = null);

/// <summary>Conducteurs partagés (GRI-04). Toutes les écritures passent l'une après l'autre.</summary>
public sealed class RundownService(PortalDbContext db, ScheduleService schedules, TimeProvider time)
{
    /// <summary>Jours proposés, à partir d'hier.</summary>
    public const int ListedDays = 15;

    public async Task<IReadOnlyList<RundownSlot>> SlotsAsync(CancellationToken cancellationToken)
    {
        var clock = await ClockAsync(cancellationToken);
        var content = await ContentAsync(cancellationToken);
        var first = clock.Today.AddDays(-1);
        var last = first.AddDays(ListedDays - 1);
        var rundowns = await db.Rundowns.AsNoTracking().Where(r => r.Date >= first && r.Date <= last)
            .ToListAsync(cancellationToken);
        var slots = new List<RundownSlot>();
        var matched = new HashSet<Guid>();
        for (var date = first; date <= last; date = date.AddDays(1))
        {
            foreach (var block in ScheduleRules.BlocksOn(content, date).Where(HasRundown))
            {
                var rundown = rundowns.FirstOrDefault(r => r.Date == date && r.ShowId == block.ShowId
                    && BlockOf(content, date, r.BlockKey, r.ShowId)?.Key == block.Key);
                if (rundown is not null)
                {
                    matched.Add(rundown.Id);
                }

                slots.Add(Slot(clock, block, rundown is not null) with { RundownId = rundown?.Id });
            }
        }

        slots.AddRange(rundowns.Where(r => !matched.Contains(r.Id)).Select(r => OrphanSlot(clock, r)));
        return [.. slots.OrderBy(s => s.Start).Select(s => Local(clock, s))];
    }

    /// <summary>Le créneau visé, avec ou sans conducteur. Nul : ni créneau ni conducteur.</summary>
    public async Task<RundownSlot?> FindSlotAsync(DateOnly date, Guid blockKey, CancellationToken cancellationToken)
    {
        var (slot, _) = await ResolveAsync(date, blockKey, await ClockAsync(cancellationToken), cancellationToken);
        return slot;
    }

    /// <summary>Lecture seule : les écrans pas encore enregistrés sont placés à leur heure.</summary>
    public async Task<RundownSheet?> SheetAsync(DateOnly date, Guid blockKey, CancellationToken cancellationToken)
    {
        var clock = await ClockAsync(cancellationToken);
        var (slot, rundown) = await ResolveAsync(date, blockKey, clock, cancellationToken);
        if (slot is null)
        {
            return null;
        }

        var items = rundown is null
            ? []
            : await db.RundownItems.AsNoTracking().Where(i => i.RundownId == rundown.Id)
                .OrderBy(i => i.Position).ThenBy(i => i.Id).ToListAsync(cancellationToken);
        var screens = await ScreensAsync(slot, items, cancellationToken);
        Arrange(clock, slot, items, screens, rundown?.StationId ?? Guid.Empty, default);

        var names = items.Select(i => i.LockedById).OfType<Guid>().Distinct().ToList();
        var holders = await db.Users.Where(u => names.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);
        var timed = items.Select(i => Timed(clock, slot, i, screens)).ToList();
        var timing = RundownRules.Compute(slot.Start, slot.End, timed);
        var now = time.GetUtcNow();
        var lines = items.Zip(timing.Lines, timed).Select(line =>
        {
            var (item, at, wanted) = line;
            var locked = item.LockedUntil > now ? item.LockedById : null;
            var screen = item.PlayoutItemId is { } id ? screens.GetValueOrDefault(id) : null;
            return new RundownLine(
                item.Id, item.Type, item.Label, item.Artist, item.DurationSeconds, item.FixedTime, item.ToCut,
                item.AudioAssetId, item.Version, locked, locked is { } holder ? holders.GetValueOrDefault(holder) : null,
                clock.ToLocal(at.Start), clock.ToLocal(at.End), at.DriftSeconds, at.TooLate,
                screen is null ? null : clock.ToLocal(screen.WindowEnd), item.PlayoutItemId,
                wanted.Fixed is { } fixedAt ? clock.ToLocal(fixedAt) : null);
        });
        return new(Local(clock, slot), [.. lines], clock.ToLocal(timing.End), timing.DriftSeconds);
    }

    /// <summary>Sons proposés : ceux de la fiche, les jingles de la station et les chroniques du créneau.</summary>
    public async Task<IReadOnlyList<RundownSound>> SoundsAsync(RundownSlot slot, CancellationToken cancellationToken)
    {
        // La base ne compare que des instants en UTC.
        var (start, end) = (slot.Start.ToUniversalTime(), slot.End.ToUniversalTime());
        var sounds = await db.AudioAssets.AsNoTracking()
            .Where(a => a.Status == AudioStatus.Ready && a.DurationMs != null
                && (a.ShowId == slot.ShowId
                    || (a.ShowId == null && a.Kind == AudioKind.Jingle)
                    || db.Segments.Any(s => s.AudioAssetId == a.Id && SegmentStatus.Open.Contains(s.Status)
                        && s.DueAt >= start && s.DueAt < end)))
            .OrderBy(a => a.Title)
            .ToListAsync(cancellationToken);
        return [.. sounds.Select(a => new RundownSound(a.Id, a.Title, Seconds(a.DurationMs!.Value), a.Kind))];
    }

    /// <summary>Crée le conducteur et y enregistre les écrans du plan.</summary>
    public async Task<string?> OpenAsync(DateOnly date, Guid blockKey, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var (error, _) = await OpenLockedAsync(date, blockKey, cancellationToken);
        if (error is null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return error;
    }

    public async Task<(string? Error, Guid Id)> AddAsync(
        DateOnly date,
        Guid blockKey,
        LineContent content,
        Guid? afterId,
        CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var (error, opened) = await OpenLockedAsync(date, blockKey, cancellationToken);
        if (opened is not var (slot, rundown))
        {
            return (error, default);
        }

        if (!RundownLineType.CanBeAdded(content.Type))
        {
            return (RundownErrors.Invalid, default);
        }

        var item = new RundownItem
        {
            StationId = rundown.StationId,
            RundownId = rundown.Id,
            Position = 0,
            Type = content.Type,
            Label = string.Empty,
        };
        if (await FillAsync(item, content, slot, cancellationToken) is { } refusal)
        {
            return (refusal, default);
        }

        var items = await ItemsAsync(rundown.Id, cancellationToken);
        if (items.Count >= RundownRules.MaxLines)
        {
            return (RundownErrors.Full, default);
        }

        var index = items.FindIndex(i => i.Id == afterId);
        items.Insert(index < 0 ? items.Count : index + 1, item);
        Number(items);
        db.RundownItems.Add(item);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (null, item.Id);
    }

    /// <summary>La personne doit tenir le verrou et avoir vu la dernière version.</summary>
    public async Task<string?> UpdateAsync(
        Guid userId, Guid itemId, int version, LineContent content, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var (item, rundown, error) = await EditableAsync(userId, itemId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (item!.Type == RundownLineType.AdBreak)
        {
            return RundownErrors.ScreenFixed;
        }

        if (item.Version != version || item.LockedById != userId)
        {
            return RundownErrors.Changed;
        }

        var slot = await SlotOfAsync(rundown!, await ClockAsync(cancellationToken), cancellationToken);
        if (await FillAsync(item, content with { Type = item.Type }, slot, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        item.Version++;
        item.LockedById = null;
        item.LockedUntil = null;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Prend le verrou, ou le prolonge.</summary>
    public async Task<string?> AcquireAsync(Guid userId, Guid itemId, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var (item, _, error) = await EditableAsync(userId, itemId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (item!.Type == RundownLineType.AdBreak)
        {
            return RundownErrors.ScreenFixed;
        }

        item.LockedById = userId;
        item.LockedUntil = time.GetUtcNow() + RundownRules.LockLease;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Rend son propre verrou. Celui d'une autre personne reste.</summary>
    public async Task ReleaseAsync(Guid userId, Guid itemId, CancellationToken cancellationToken) =>
        await db.RundownItems.Where(i => i.Id == itemId && i.LockedById == userId).ExecuteUpdateAsync(
            s => s.SetProperty(i => i.LockedById, (Guid?)null).SetProperty(i => i.LockedUntil, (DateTimeOffset?)null),
            cancellationToken);

    /// <summary>Met la ligne après une autre, ou en tête.</summary>
    public async Task<string?> MoveAsync(
        Guid userId, Guid itemId, Guid? afterId, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var (item, rundown, error) = await EditableAsync(userId, itemId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        // On part de l'ordre affiché : les écrans libres y sont à leur heure.
        var clock = await ClockAsync(cancellationToken);
        var slot = await SlotOfAsync(rundown!, clock, cancellationToken);
        var items = await ItemsAsync(rundown!.Id, cancellationToken);
        var screens = await ScreensAsync(slot, items, cancellationToken);
        db.RundownItems.AddRange(Arrange(clock, slot, items, screens, rundown.StationId, rundown.Id));
        var moved = items.Single(i => i.Id == item!.Id);
        var before = items.ToList();
        items.Remove(moved);
        var index = afterId is { } id ? items.FindIndex(i => i.Id == id) + 1 : 0;
        if (afterId is not null && index == 0)
        {
            return RundownErrors.Invalid;
        }

        items.Insert(index, moved);
        if (moved.Type == RundownLineType.AdBreak && LeavesTolerance(clock, slot, screens, moved, before, items))
        {
            return RundownErrors.ScreenTolerance;
        }

        Pin(moved, before, items);
        Number(items);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    public async Task<string?> RemoveAsync(Guid userId, Guid itemId, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var (item, _, error) = await EditableAsync(userId, itemId, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (item!.Type == RundownLineType.AdBreak)
        {
            return RundownErrors.ScreenFixed;
        }

        item.DeletedAt = time.GetUtcNow();
        item.LockedById = null;
        item.LockedUntil = null;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Annule un retrait.</summary>
    public async Task<string?> RestoreAsync(Guid itemId, CancellationToken cancellationToken)
    {
        await using var transaction = await LockAsync(cancellationToken);
        var item = await db.RundownItems.IgnoreQueryFilters()
            .SingleOrDefaultAsync(i => i.Id == itemId && i.DeletedAt != null, cancellationToken);
        if (item is null)
        {
            return RundownErrors.NotFound;
        }

        var items = await ItemsAsync(item.RundownId, cancellationToken);
        if (items.Count >= RundownRules.MaxLines)
        {
            return RundownErrors.Full;
        }

        item.DeletedAt = null;
        items.Insert(Math.Min(item.Position, items.Count), item);
        Number(items);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    /// <summary>Émission du conducteur d'une ligne, retirée ou non : c'est elle qui porte les droits.</summary>
    public Task<Guid?> ShowOfLineAsync(Guid itemId, CancellationToken cancellationToken) =>
        db.RundownItems.IgnoreQueryFilters().Where(i => i.Id == itemId)
            .Join(db.Rundowns, i => i.RundownId, r => r.Id, (_, r) => (Guid?)r.ShowId)
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>Créneau actuel du conducteur d'une ligne, ou nul si elle n'existe pas.</summary>
    public async Task<RundownSlot?> SlotOfLineAsync(Guid itemId, CancellationToken cancellationToken)
    {
        var rundown = await db.RundownItems.IgnoreQueryFilters().Where(i => i.Id == itemId)
            .Join(db.Rundowns, i => i.RundownId, r => r.Id, (_, r) => r)
            .SingleOrDefaultAsync(cancellationToken);
        return rundown is null
            ? null
            : await SlotOfAsync(rundown, await ClockAsync(cancellationToken), cancellationToken);
    }

    private async Task<(string? Error, (RundownSlot, Rundown)? Opened)> OpenLockedAsync(
        DateOnly date, Guid blockKey, CancellationToken cancellationToken)
    {
        var clock = await ClockAsync(cancellationToken);
        var (slot, rundown) = await ResolveAsync(date, blockKey, clock, cancellationToken);
        if (slot is null)
        {
            return (RundownErrors.NotFound, null);
        }

        if (slot.Orphan && rundown is null)
        {
            return (RundownErrors.Orphan, null);
        }

        var local = clock.ToLocal(slot.Start);
        var duration = (int)(slot.End - slot.Start).TotalMinutes;
        if (rundown is null)
        {
            rundown = new()
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(cancellationToken),
                ShowId = slot.ShowId,
                Date = date,
                BlockKey = await SlotKeyAsync(date, slot.BlockKey, cancellationToken),
                Time = TimeOnly.FromDateTime(local.DateTime),
                DurationMinutes = duration,
            };
            db.Rundowns.Add(rundown);
        }
        else if (!slot.Orphan)
        {
            // Le créneau a pu être remplacé ou déplacé depuis : le conducteur suit son horaire.
            rundown.Time = TimeOnly.FromDateTime(local.DateTime);
            rundown.DurationMinutes = duration;
        }

        await db.SaveChangesAsync(cancellationToken);
        var items = await ItemsAsync(rundown.Id, cancellationToken);
        var screens = await ScreensAsync(slot, items, cancellationToken);
        var gone = items.Where(i => i.PlayoutItemId is { } id && !screens.ContainsKey(id)).ToList();
        db.RundownItems.RemoveRange(gone);
        items.RemoveAll(gone.Contains);
        var added = Arrange(clock, slot, items, screens, rundown.StationId, rundown.Id);
        foreach (var item in items.Where(i => i.PlayoutItemId is not null))
        {
            var screen = screens[item.PlayoutItemId!.Value];
            item.Label = screen.Label;
            item.DurationSeconds = Seconds(screen.Media.Sum(m => m.DurationMs));
        }

        Number(items);
        db.RundownItems.AddRange(added);
        await db.SaveChangesAsync(cancellationToken);
        return (null, (slot, rundown));
    }

    /// <summary>
    /// Met à leur heure les écrans que personne n'a déplacés et ajoute les absents. Renvoie les lignes ajoutées.
    /// </summary>
    private static List<RundownItem> Arrange(
        StationClock clock,
        RundownSlot slot,
        List<RundownItem> items,
        Dictionary<Guid, PlayoutItem> screens,
        Guid stationId,
        Guid rundownId = default)
    {
        var present = items.Select(i => i.PlayoutItemId).OfType<Guid>().ToHashSet();
        items.RemoveAll(i => i.PlayoutItemId is { } id && !screens.ContainsKey(id));
        var added = screens.Values.Where(s => !present.Contains(s.Id)).Select(screen => new RundownItem
        {
            // Sans conducteur enregistré, l'écran du plan sert d'identifiant.
            Id = rundownId == default ? screen.Id : Guid.CreateVersion7(),
            StationId = stationId,
            RundownId = rundownId,
            Position = 0,
            Type = RundownLineType.AdBreak,
            Label = screen.Label,
            DurationSeconds = Seconds(screen.Media.Sum(m => m.DurationMs)),
            PlayoutItemId = screen.Id,
        }).ToList();
        var floating = items.Where(i => i.PlayoutItemId is not null && !i.Pinned).Concat(added)
            .OrderBy(i => screens[i.PlayoutItemId!.Value].DueAt).ThenBy(i => i.PlayoutItemId).ToList();
        items.RemoveAll(floating.Contains);
        foreach (var item in floating)
        {
            var screen = screens[item.PlayoutItemId!.Value];
            var timed = items.Select(i => Timed(clock, slot, i, screens)).ToList();
            items.Insert(RundownRules.InsertionIndex(slot.Start, timed, screen.DueAt, screen.WindowEnd), item);
        }

        return added;
    }

    /// <summary>
    /// Déplacer un écran, ou une ligne de l'autre côté d'un écran, fige sa place : sinon il reviendrait à son
    /// heure et le déplacement serait perdu.
    /// </summary>
    private static void Pin(RundownItem moved, List<RundownItem> before, List<RundownItem> after)
    {
        foreach (var screen in after.Where(i => i.PlayoutItemId is not null))
        {
            if (screen == moved
                || (before.IndexOf(moved) < before.IndexOf(screen)) != (after.IndexOf(moved) < after.IndexOf(screen)))
            {
                screen.Pinned = true;
            }
        }
    }

    /// <summary>Un déplacement ne doit pas pousser l'écran après sa tolérance.</summary>
    private static bool LeavesTolerance(
        StationClock clock,
        RundownSlot slot,
        Dictionary<Guid, PlayoutItem> screens,
        RundownItem moved,
        List<RundownItem> before,
        List<RundownItem> after)
    {
        var (old, now) = (At(before), At(after));
        return now.TooLate && now.Start > old.Start;

        LineTiming At(List<RundownItem> items) => RundownRules.Compute(
            slot.Start, slot.End, items.Select(i => Timed(clock, slot, i, screens)).ToList())
            .Lines[items.IndexOf(moved)];
    }

    private static TimedLine Timed(
        StationClock clock, RundownSlot slot, RundownItem item, Dictionary<Guid, PlayoutItem> screens)
    {
        if (item.PlayoutItemId is { } id && screens.TryGetValue(id, out var screen))
        {
            return new(item.DurationSeconds, Earliest: screen.DueAt, Latest: screen.WindowEnd);
        }

        DateTimeOffset? wanted = null;
        if (item.FixedTime is { } fixedTime)
        {
            // Une heure avant le début du créneau désigne le lendemain (émission qui passe minuit).
            var start = clock.ToLocal(slot.Start).DateTime;
            var date = DateOnly.FromDateTime(start);
            var next = fixedTime < TimeOnly.FromDateTime(start)
                && DateOnly.FromDateTime(clock.ToLocal(slot.End).DateTime) > date;
            wanted = clock.Resolve(next ? date.AddDays(1) : date, fixedTime).Utc;
        }

        return new(item.DurationSeconds, wanted);
    }

    private async Task<Dictionary<Guid, PlayoutItem>> ScreensAsync(
        RundownSlot slot, List<RundownItem> items, CancellationToken cancellationToken)
    {
        if (slot.Orphan)
        {
            return [];
        }

        return await db.PlayoutItems.AsNoTracking().Include(p => p.Media)
            .Where(p => p.Source == PlayoutSource.AdBreak && p.Status != PlayoutStatus.Cancelled
                && p.DueAt >= slot.Start && p.DueAt < slot.End)
            .ToDictionaryAsync(p => p.Id, cancellationToken);
    }

    /// <summary>Remplit la ligne. Un son impose sa durée et, sans libellé, son titre.</summary>
    private async Task<string?> FillAsync(
        RundownItem item, LineContent content, RundownSlot slot, CancellationToken cancellationToken)
    {
        var label = content.Label?.Trim();
        var duration = content.DurationSeconds;
        Guid? sound = null;
        if (item.Type == RundownLineType.Sound)
        {
            // Un son déjà sur la ligne reste accepté, même s'il n'est plus proposé.
            if (content.AudioAssetId is { } kept && kept == item.AudioAssetId)
            {
                (sound, duration) = (kept, item.DurationSeconds);
            }
            else
            {
                var chosen = (await SoundsAsync(slot, cancellationToken))
                    .FirstOrDefault(s => s.Id == content.AudioAssetId);
                if (chosen is null)
                {
                    return RundownErrors.Invalid;
                }

                (sound, duration) = (chosen.Id, chosen.DurationSeconds);
                label = string.IsNullOrEmpty(label) ? chosen.Title : label;
            }
        }

        var artist = item.Type == RundownLineType.Title && !string.IsNullOrWhiteSpace(content.Artist)
            ? content.Artist.Trim()
            : null;
        if (!RundownRules.IsValidContent(item.Type, label, artist, duration))
        {
            return RundownErrors.Invalid;
        }

        item.Label = label!;
        item.Artist = artist;
        item.DurationSeconds = duration;
        item.FixedTime = content.FixedTime;
        item.ToCut = content.ToCut;
        item.AudioAssetId = sound;
        return null;
    }

    private async Task<(RundownItem? Item, Rundown? Rundown, string? Error)> EditableAsync(
        Guid userId, Guid itemId, CancellationToken cancellationToken)
    {
        var item = await db.RundownItems.SingleOrDefaultAsync(i => i.Id == itemId, cancellationToken);
        if (item is null)
        {
            return (null, null, RundownErrors.NotFound);
        }

        var rundown = await db.Rundowns.SingleAsync(r => r.Id == item.RundownId, cancellationToken);
        return item.IsLockedFor(userId, time.GetUtcNow())
            ? (item, rundown, RundownErrors.Locked)
            : (item, rundown, null);
    }

    /// <summary>
    /// <paramref name="blockKey"/> désigne un bloc de la grille, sinon un conducteur dont le créneau a disparu.
    /// </summary>
    private async Task<(RundownSlot? Slot, Rundown? Rundown)> ResolveAsync(
        DateOnly date, Guid blockKey, StationClock clock, CancellationToken cancellationToken)
    {
        var content = await ContentAsync(cancellationToken);
        var rundowns = await db.Rundowns.Where(r => r.Date == date).ToListAsync(cancellationToken);
        if (BlockOf(content, date, blockKey, null) is { } block)
        {
            // Si le créneau a changé d'émission, l'ancien conducteur n'est pas le sien.
            var own = rundowns.FirstOrDefault(r =>
                r.ShowId == block.ShowId && BlockOf(content, date, r.BlockKey, r.ShowId)?.Key == block.Key);
            return (Slot(clock, block, own is not null), own);
        }

        var orphan = rundowns.FirstOrDefault(r =>
            r.Id == blockKey && BlockOf(content, date, r.BlockKey, r.ShowId) is null);
        return (orphan is null ? null : OrphanSlot(clock, orphan), orphan);
    }

    /// <summary>Pour une exception qui remplace un créneau, la clé de celui-ci.</summary>
    public async Task<Guid> SlotKeyAsync(DateOnly date, Guid blockKey, CancellationToken cancellationToken) =>
        (await ContentAsync(cancellationToken)).Exceptions
            .FirstOrDefault(e => e.Date == date && e.Key == blockKey)?.SlotKey ?? blockKey;

    /// <summary>Le créneau actuel d'un conducteur enregistré.</summary>
    private async Task<RundownSlot> SlotOfAsync(
        Rundown rundown, StationClock clock, CancellationToken cancellationToken)
    {
        var content = await ContentAsync(cancellationToken);
        return BlockOf(content, rundown.Date, rundown.BlockKey, rundown.ShowId) is { } block
            ? Slot(clock, block, true)
            : OrphanSlot(clock, rundown);
    }

    /// <summary>Le bloc désigné, ou celui de l'exception qui le remplace ce jour-là pour la même émission.</summary>
    private static PlannedBlock? BlockOf(ScheduleContent content, DateOnly date, Guid key, Guid? showId)
    {
        var blocks = ScheduleRules.BlocksOn(content, date).Where(HasRundown)
            .Where(b => showId is null || b.ShowId == showId).ToList();
        return blocks.FirstOrDefault(b => b.Key == key)
            ?? blocks.FirstOrDefault(b => content.Exceptions.Any(e =>
                e.Key == b.Key && e.Date == date && e.SlotKey == key));
    }

    private static bool HasRundown(PlannedBlock block) =>
        block.ShowId is not null && block.Kind != ScheduleKind.Music;

    private static RundownSlot Slot(StationClock clock, PlannedBlock block, bool prepared) => new(
        block.Date, block.Key, block.ShowId!.Value, block.Kind,
        clock.Resolve(block.Date, block.Time).Utc,
        EndOf(clock, block.Date, block.Time, block.DurationMinutes),
        prepared, false);

    /// <summary>Sans bloc, le conducteur se désigne par son propre identifiant.</summary>
    private static RundownSlot OrphanSlot(StationClock clock, Rundown rundown) => new(
        rundown.Date, rundown.Id, rundown.ShowId, ScheduleKind.Live,
        clock.Resolve(rundown.Date, rundown.Time).Utc,
        EndOf(clock, rundown.Date, rundown.Time, rundown.DurationMinutes),
        true, true, rundown.Id);

    private static DateTimeOffset EndOf(StationClock clock, DateOnly date, TimeOnly start, int minutes)
    {
        var end = date.ToDateTime(start).AddMinutes(minutes);
        return clock.Resolve(DateOnly.FromDateTime(end), TimeOnly.FromDateTime(end)).Utc;
    }

    private static RundownSlot Local(StationClock clock, RundownSlot slot) =>
        slot with { Start = clock.ToLocal(slot.Start), End = clock.ToLocal(slot.End) };

    private static int Seconds(int milliseconds) => (int)Math.Round(milliseconds / 1000.0, MidpointRounding.AwayFromZero);

    private static void Number(List<RundownItem> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            items[i].Position = i;
        }
    }

    private Task<List<RundownItem>> ItemsAsync(Guid rundownId, CancellationToken cancellationToken) =>
        db.RundownItems.Where(i => i.RundownId == rundownId).OrderBy(i => i.Position).ThenBy(i => i.Id)
            .ToListAsync(cancellationToken);

    private async Task<ScheduleContent> ContentAsync(CancellationToken cancellationToken) =>
        (await schedules.PublishedAsync(cancellationToken))?.ToContent() ?? ScheduleContent.Empty;

    private async Task<IDbContextTransaction> LockAsync(CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM station FOR NO KEY UPDATE", cancellationToken);
        return transaction;
    }

    private async Task<StationClock> ClockAsync(CancellationToken cancellationToken) => StationClock.TryCreate(
        await db.Stations.Select(s => s.TimeZone).SingleAsync(cancellationToken), time)!;
}
