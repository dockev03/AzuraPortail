using AzuraPortail.Core.Time;

namespace AzuraPortail.Core.Schedules;

/// <summary>Codes d'erreur stables de la grille.</summary>
public static class ScheduleErrors
{
    public const string NotFound = "not_found";
    public const string Invalid = "schedule_invalid";
    public const string Changed = "schedule_changed";
    public const string NoDraft = "schedule_no_draft";
    public const string Overlap = "schedule_overlap";
    public const string Orphan = "schedule_orphan";
    public const string Inactive = "schedule_show_inactive";
    public const string GapsNotConfirmed = "schedule_gaps";
}

/// <summary>Règles de la grille (GRI-01, GRI-02). Tout se compte en heure locale, puis se convertit.</summary>
public static class ScheduleRules
{
    /// <summary>Pas de la grille : heures et durées en sont des multiples.</summary>
    public const int StepMinutes = 5;

    public const int DayMinutes = 24 * 60;
    public const int WeekMinutes = 7 * DayMinutes;
    public const int MaxSlots = 500;
    public const int MaxExceptions = 500;

    /// <summary>Les changements d'heure sont signalés un an à l'avance.</summary>
    private const int SkippedHorizonDays = 366;

    /// <summary>Minutes depuis lundi 0h.</summary>
    public static int WeekMinute(DayOfWeek day, TimeOnly time) => ((((int)day + 6) % 7) * DayMinutes) + Minute(time);

    public static bool IsValid(ScheduleContent content) =>
        content.Slots.Count <= MaxSlots
        && content.Exceptions.Count <= MaxExceptions
        && content.Slots.Select(s => s.Key).Concat(content.Exceptions.Select(e => e.Key))
            .GroupBy(key => key).All(group => group.Key != Guid.Empty && group.Count() == 1)
        && content.Slots.All(s => Enum.IsDefined(s.Day) && IsValidBlock(s.Time, s.DurationMinutes, s.Kind, s.ShowId, s.ClockId))
        && content.Exceptions.All(IsValidException)
        && content.Exceptions.Where(e => e.SlotKey is not null)
            .GroupBy(e => (e.Date, e.SlotKey)).All(group => group.Count() == 1);

    private static bool IsValidException(ExceptionContent e) => e.Action switch
    {
        ExceptionAction.Cancel => e is
        { SlotKey: not null, Time: null, DurationMinutes: null, Kind: null, ShowId: null, ClockId: null },
        ExceptionAction.Add => e.SlotKey is null && IsValidBlock(e.Time, e.DurationMinutes, e.Kind, e.ShowId, e.ClockId),
        ExceptionAction.Replace => e.SlotKey is not null
            && IsValidBlock(e.Time, e.DurationMinutes, e.Kind, e.ShowId, e.ClockId),
        _ => false,
    };

    private static bool IsValidBlock(TimeOnly? time, int? duration, string? kind, Guid? showId, Guid? clockId) =>
        time is { } start && start.Ticks % (StepMinutes * TimeSpan.TicksPerMinute) == 0
        && duration is >= StepMinutes and <= DayMinutes && duration % StepMinutes == 0
        && ScheduleKind.IsKnown(kind)
        && (showId is not null || kind == ScheduleKind.Music)
        && (clockId is null || kind == ScheduleKind.Music);

    /// <summary>Blocs qui commencent à cette date, exceptions appliquées, dans l'ordre.</summary>
    public static IReadOnlyList<PlannedBlock> BlocksOn(ScheduleContent content, DateOnly date)
    {
        var exceptions = content.Exceptions.Where(e => e.Date == date).ToList();
        var replaced = exceptions.Select(e => e.SlotKey).OfType<Guid>().ToHashSet();
        var slots = content.Slots.Where(s => s.Day == date.DayOfWeek).ToList();
        var kept = slots.Where(s => !replaced.Contains(s.Key))
            .Select(s => new PlannedBlock(s.Key, date, s.Time, s.DurationMinutes, s.Kind, s.ShowId, false, s.ClockId));
        var added = exceptions
            .Where(e => e.Action != ExceptionAction.Cancel && !IsOrphan(content, e))
            .Select(e => new PlannedBlock(
                e.Key, date, e.Time!.Value, e.DurationMinutes!.Value, e.Kind!, e.ShowId, true, e.ClockId));
        return [.. kept.Concat(added).OrderBy(b => b.Time).ThenBy(b => b.Key)];
    }

    /// <summary>
    /// Blocs qui passent entre ces deux dates incluses. Début et fin sont convertis chacun depuis l'heure locale :
    /// deux blocs voisins restent jointifs quel que soit le changement d'heure. Un bloc entièrement dans l'heure
    /// supprimée disparaît, un bloc qui couvre l'heure répétée dure une heure de plus.
    /// </summary>
    public static IReadOnlyList<AiringBlock> Airings(
        ScheduleContent content, StationClock clock, DateOnly first, DateOnly last)
    {
        var from = clock.DayOf(first).StartUtc;
        return
        [
            .. Dates(first.AddDays(-1), last)
                .SelectMany(date => BlocksOn(content, date))
                .Select(block => Resolve(block, clock))
                .Where(block => block.EndUtc > block.StartUtc && block.EndUtc > from)
                .OrderBy(block => block.StartUtc),
        ];
    }

    /// <summary>Ce qui est prévu à cet instant, ou null dans un trou.</summary>
    public static PlannedBlock? BlockAt(ScheduleContent content, StationClock clock, DateTimeOffset instant)
    {
        var date = clock.DateOf(instant);
        return Airings(content, clock, date, date)
            .FirstOrDefault(b => b.StartUtc <= instant && instant < b.EndUtc)?.Planned;
    }

    /// <summary>Créneau de la semaine type à cette minute de la semaine, ou null.</summary>
    public static SlotContent? SlotAt(ScheduleContent content, int weekMinute) =>
        content.Slots.FirstOrDefault(s =>
            (weekMinute - WeekMinute(s.Day, s.Time) + WeekMinutes) % WeekMinutes < s.DurationMinutes);

    /// <summary>Trous, chevauchements, exceptions sans créneau et créneaux sautés, à partir d'aujourd'hui.</summary>
    public static IReadOnlyList<ScheduleIssue> Check(ScheduleContent content, StationClock clock)
    {
        var today = clock.Today;
        var upcoming = content.Exceptions.Where(e => e.Date >= today).ToList();

        // Un bloc peut finir le lendemain : une exception touche donc deux dates.
        var touched = content.Exceptions.SelectMany(e => new[] { e.Date, e.Date.AddDays(1) })
            .Where(date => date >= today).Distinct().Order();
        return
        [
            .. WeekOverlaps(content.Slots),
            .. WeekGaps(content.Slots),
            .. upcoming.Where(e => IsOrphan(content, e)).Select(e => new ScheduleIssue(
                ScheduleIssueType.Orphan, e.Date.DayOfWeek, e.Date, e.Time ?? default, 0, [e.Key])),
            .. touched.SelectMany(date => DateIssues(content, date)),
            .. Skipped(content, clock, today),
        ];
    }

    /// <summary>Différences entre deux versions. Une exception passée ne compte plus.</summary>
    public static ScheduleDiff Diff(ScheduleContent before, ScheduleContent after, DateOnly today) => new(
        Changes(before.Slots, after.Slots, s => s.Key),
        Changes(
            before.Exceptions.Where(e => e.Date >= today), after.Exceptions.Where(e => e.Date >= today), e => e.Key));

    private static AiringBlock Resolve(PlannedBlock block, StationClock clock)
    {
        var start = block.Date.ToDateTime(block.Time);
        var end = start.AddMinutes(block.DurationMinutes);
        return new(
            block,
            clock.Resolve(block.Date, block.Time).Utc,
            clock.Resolve(DateOnly.FromDateTime(end), TimeOnly.FromDateTime(end)).Utc);
    }

    private static bool IsOrphan(ScheduleContent content, ExceptionContent exception) =>
        exception.SlotKey is { } key
        && !content.Slots.Any(s => s.Key == key && s.Day == exception.Date.DayOfWeek);

    private static IEnumerable<ScheduleIssue> WeekOverlaps(IReadOnlyList<SlotContent> slots)
    {
        var ordered = slots.Select(s => (Slot: s, Start: WeekMinute(s.Day, s.Time))).OrderBy(s => s.Start).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            for (var j = i + 1; j < ordered.Count; j++)
            {
                var (first, second) = (ordered[i], ordered[j]);

                // Le second commence pendant le premier, ou le premier pendant la fin du second passée à lundi.
                var overlap = Shared(first.Start, first.Slot.DurationMinutes, second.Start, second.Slot.DurationMinutes)
                    ?? Shared(
                        first.Start + WeekMinutes, first.Slot.DurationMinutes, second.Start, second.Slot.DurationMinutes);
                if (overlap is { } found)
                {
                    yield return WeekIssue(
                        ScheduleIssueType.Overlap, found.Start, found.Duration, [first.Slot.Key, second.Slot.Key]);
                }
            }
        }
    }

    private static IEnumerable<ScheduleIssue> WeekGaps(IReadOnlyList<SlotContent> slots)
    {
        // Ce qui dépasse dimanche minuit occupe le début du lundi.
        var gaps = Gaps(
            slots.Select(s => (Start: WeekMinute(s.Day, s.Time), s.DurationMinutes))
                .SelectMany(s => new[] { s, (s.Start - WeekMinutes, s.DurationMinutes) }),
            WeekMinutes).ToList();

        // Un trou de dimanche soir à lundi matin est un seul trou.
        if (gaps.Count > 1 && gaps[0].Start == 0 && gaps[^1].Start + gaps[^1].Duration == WeekMinutes)
        {
            gaps[^1] = (gaps[^1].Start, gaps[^1].Duration + gaps[0].Duration);
            gaps.RemoveAt(0);
        }

        return gaps.Select(gap => WeekIssue(ScheduleIssueType.Gap, gap.Start, gap.Duration, []));
    }

    /// <summary>Seulement ce que l'exception change : le reste est déjà signalé sur la semaine type.</summary>
    private static IEnumerable<ScheduleIssue> DateIssues(ScheduleContent content, DateOnly date)
    {
        var blocks = BlocksOn(content, date.AddDays(-1)).Select(b => (Block: b, Start: Minute(b.Time) - DayMinutes))
            .Concat(BlocksOn(content, date).Select(b => (Block: b, Start: Minute(b.Time)))).ToList();
        for (var i = 0; i < blocks.Count; i++)
        {
            for (var j = i + 1; j < blocks.Count; j++)
            {
                var (first, second) = (blocks[i], blocks[j]);
                if ((first.Block.IsException || second.Block.IsException)
                    && Shared(first.Start, first.Block.DurationMinutes, second.Start, second.Block.DurationMinutes)
                        is { } found
                    && found.Start + found.Duration > 0)
                {
                    // La part de la veille est signalée à la veille.
                    var start = Math.Max(found.Start, 0);
                    yield return DateIssue(
                        ScheduleIssueType.Overlap, date, start, found.Start + found.Duration - start,
                        [first.Block.Key, second.Block.Key]);
                }
            }
        }

        var usual = Gaps(
            content.Slots.SelectMany(s => new[]
            {
                (Start: WeekMinute(s.Day, s.Time) - WeekMinute(date.DayOfWeek, default), s.DurationMinutes),
                (Start: WeekMinute(s.Day, s.Time) - WeekMinute(date.DayOfWeek, default) - WeekMinutes, s.DurationMinutes),
            }),
            DayMinutes).ToList();
        foreach (var gap in Gaps(blocks.Select(b => (b.Start, b.Block.DurationMinutes)), DayMinutes))
        {
            if (!usual.Any(u => u.Start <= gap.Start && gap.Start + gap.Duration <= u.Start + u.Duration))
            {
                yield return DateIssue(ScheduleIssueType.Gap, date, gap.Start, gap.Duration, []);
            }
        }
    }

    private static IEnumerable<ScheduleIssue> Skipped(ScheduleContent content, StationClock clock, DateOnly today) =>
        Dates(today, today.AddDays(SkippedHorizonDays))
            .Where(date => clock.DayOf(date) is var day && day.EndUtc - day.StartUtc < TimeSpan.FromHours(24))
            .SelectMany(date => BlocksOn(content, date))
            .Where(block => Resolve(block, clock) is var airing && airing.EndUtc <= airing.StartUtc)
            .Select(block => DateIssue(
                ScheduleIssueType.Skipped, block.Date, Minute(block.Time), block.DurationMinutes, [block.Key]));

    /// <summary>Parties de [0, length[ qu'aucun intervalle ne couvre.</summary>
    private static IEnumerable<(int Start, int Duration)> Gaps(IEnumerable<(int Start, int Duration)> busy, int length)
    {
        var free = 0;
        foreach (var (start, duration) in busy.OrderBy(b => b.Start))
        {
            if (start >= length)
            {
                break;
            }

            if (start > free)
            {
                yield return (free, start - free);
            }

            free = Math.Max(free, start + duration);
        }

        if (free < length)
        {
            yield return (free, length - free);
        }
    }

    private static (int Start, int Duration)? Shared(int start, int duration, int otherStart, int otherDuration)
    {
        var from = Math.Max(start, otherStart);
        var to = Math.Min(start + duration, otherStart + otherDuration);
        return from < to ? (from, to - from) : null;
    }

    private static List<Change<T>> Changes<T>(IEnumerable<T> before, IEnumerable<T> after, Func<T, Guid> key)
        where T : class
    {
        var old = before.ToDictionary(key);
        var changes = new List<Change<T>>();
        foreach (var item in after)
        {
            if (!old.Remove(key(item), out var previous))
            {
                changes.Add(new(null, item));
            }
            else if (!previous.Equals(item))
            {
                changes.Add(new(previous, item));
            }
        }

        return [.. old.Values.Select(item => new Change<T>(item, null)), .. changes];
    }

    private static ScheduleIssue WeekIssue(string type, int start, int duration, IReadOnlyList<Guid> keys)
    {
        var minute = start % WeekMinutes;
        return new(
            type, (DayOfWeek)(((minute / DayMinutes) + 1) % 7), null, Time(minute % DayMinutes), duration, keys);
    }

    private static ScheduleIssue DateIssue(
        string type, DateOnly date, int start, int duration, IReadOnlyList<Guid> keys)
    {
        var day = date.AddDays(start / DayMinutes);
        return new(type, day.DayOfWeek, day, Time(start % DayMinutes), duration, keys);
    }

    private static IEnumerable<DateOnly> Dates(DateOnly first, DateOnly last)
    {
        for (var date = first; date <= last; date = date.AddDays(1))
        {
            yield return date;
        }
    }

    private static int Minute(TimeOnly time) => (time.Hour * 60) + time.Minute;

    private static TimeOnly Time(int minute) => new(minute / 60, minute % 60);
}
