using AzuraPortail.Core.Music;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Music;

/// <summary>Pourquoi un titre d'une liste préparée est à regarder. Les écarts reprennent <see cref="Relaxation"/>.</summary>
public static class PreparedWarning
{
    public const string Unavailable = "unavailable";
    public const string Forbidden = "forbidden";
}

internal sealed record PreparedJudgement(
    IReadOnlyDictionary<Guid, Track> Tracks,
    IReadOnlyDictionary<Guid, ClockCategory> Categories,
    IReadOnlyDictionary<Guid, string> Warnings);

public sealed partial class ClockPlanner
{
    /// <summary>
    /// Liste d'un créneau entier, pour une émission préparée (VT-06) : rien n'est enregistré ni envoyé au plan.
    /// Les écarts tiennent compte du journal, des heures déjà générées avant le créneau et des autres listes.
    /// </summary>
    internal async Task<IReadOnlyList<HourPick>> GenerateBlockAsync(
        Guid stationId, MusicClock clock, DateTimeOffset start, DateTimeOffset end,
        IReadOnlyList<Interruption> interruptions, IEnumerable<(Guid TrackId, DateTimeOffset At)> prepared,
        CancellationToken cancellationToken)
    {
        var context = await LoadBeforeAsync(stationId, start, prepared, cancellationToken);
        var categories = context.CategoriesOf(clock);
        var picks = new List<HourPick>();
        var at_ = start;
        foreach (var hour in HourGenerator.Hours(start, end, context.ToLocal))
        {
            // Le titre à cheval sur l'heure pile finit d'abord : la suite part de là. Réserve à la fin du créneau.
            var from = at_ > hour.Start ? at_ : hour.Start;
            if (from >= hour.End)
            {
                continue;
            }

            var generated = HourGenerator.Generate(
                new(from, hour.End, categories,
                    [.. interruptions.Where(i => i.At >= hour.Start && i.At < hour.End)],
                    new Dictionary<int, FixedPick>(),
                    hour.End == end ? HourGenerator.ReserveTracks : 0),
                context.ByCategory, context.Timeline, context.Rules, context.ToLocal, Seeded(hour.Start));
            picks.AddRange(generated.Select(p => p with { Position = picks.Count + p.Position }));
            if (generated.LastOrDefault(p => p.Track is not null) is { Track: { } last } pick)
            {
                at_ = pick.At + last.Duration;
            }
        }

        return picks;
    }

    /// <summary>
    /// Juge les titres d'une liste à leur heure estimée : disparu, tranche interdite, ou écart rompu par ce qui le
    /// précède. Rien n'est corrigé.
    /// </summary>
    internal async Task<PreparedJudgement> JudgeAsync(
        Guid stationId, DateTimeOffset start, IReadOnlyList<PreparedItem> items, IReadOnlyList<DateTimeOffset> times,
        IEnumerable<(Guid TrackId, DateTimeOffset At)> prepared, CancellationToken cancellationToken)
    {
        var context = await LoadBeforeAsync(stationId, start, prepared, cancellationToken);
        var warnings = new Dictionary<Guid, string>();
        foreach (var (position, item) in items.Index())
        {
            if (item.IsVoice || item.Gap is not null)
            {
                continue;
            }

            if (item.TrackId is not { } id || !context.Candidates.TryGetValue(id, out var track))
            {
                warnings[item.Id] = PreparedWarning.Unavailable;
                continue;
            }

            var at = times[position];
            var category = context.Categories.GetValueOrDefault(item.CategoryId ?? track.CategoryId)
                ?? new ClockCategory(track.CategoryId);
            var broken = context.Timeline.IsNeighbour(track.Keys, at)
                ? Relaxation.Title
                : context.Timeline.Broken(track.Keys, category, context.Rules, at, _tolerance);
            if (HourGenerator.IsForbidden(track, context.ToLocal(at)))
            {
                warnings[item.Id] = PreparedWarning.Forbidden;
            }
            else if (broken != Relaxation.None)
            {
                warnings[item.Id] = broken;
            }

            context.Timeline.Add(track.Keys, at);
        }

        return new(context.Tracks, context.Categories, warnings);
    }

    /// <summary>Titre possible à cet instant ? Sinon, le code de refus.</summary>
    internal async Task<string?> RefusalAsync(
        Guid stationId, Guid trackId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var context = await LoadAsync(stationId, [], cancellationToken);
        return !context.Candidates.TryGetValue(trackId, out var track) ? ClockErrors.TrackUnavailable
            : HourGenerator.IsForbidden(track, context.ToLocal(at)) ? ClockErrors.TrackForbidden
            : null;
    }

    private async Task<Context> LoadBeforeAsync(
        Guid stationId, DateTimeOffset start, IEnumerable<(Guid TrackId, DateTimeOffset At)> prepared,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var hours = await db.ClockHours.AsNoTracking().Include(h => h.Picks)
            .Where(h => h.StationId == stationId && h.EndsAt > now && h.StartsAt < start)
            .ToListAsync(cancellationToken);
        var context = await LoadAsync(stationId, hours, cancellationToken);
        foreach (var (trackId, at) in prepared)
        {
            if (context.Tracks.TryGetValue(trackId, out var track))
            {
                context.Timeline.Add(KeysOf(track), at);
            }
        }

        return context;
    }

    /// <summary>Titres des listes à venir, à leur heure estimée. Ceux que le journal a déjà pu dire sont laissés de côté.</summary>
    internal async Task<List<(Guid TrackId, DateTimeOffset At)>> PreparedTitlesAsync(
        Guid stationId, Guid? except, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var lists = await db.PreparedShows.AsNoTracking().Include(s => s.Items)
            .Where(s => s.StationId == stationId && s.EndsAt > now && s.Id != except && s.Hold == null
                && s.AirState != PreparedAirState.Live)
            .ToListAsync(cancellationToken);
        var ids = lists.SelectMany(l => l.Items).Select(i => i.TrackId).OfType<Guid>().Distinct().ToList();
        var aired = (await db.Tracks.AsNoTracking().Where(t => ids.Contains(t.Id)).ToListAsync(cancellationToken))
            .ToDictionary(t => t.Id, t => t.AiredMs);
        return
        [
            .. lists.SelectMany(list =>
            {
                var items = list.Items.OrderBy(i => i.Position).ToList();
                var times = PreparedList.Times(items, list.StartsAt, aired, []);
                return items.Select((item, index) => (Item: item, At: times[index]))
                    .Where(e => e.Item is { TrackId: not null, Reserve: false } && e.At >= now.AddMinutes(-15))
                    .Select(e => (e.Item.TrackId!.Value, e.At));
            }),
        ];
    }
}
