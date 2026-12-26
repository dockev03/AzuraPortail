namespace AzuraPortail.Core.Music;

/// <summary>Langues des titres d'un ensemble (playlist, journal d'une période).</summary>
public readonly record struct LanguageMix(double French, double Other, double Unknown, double Instrumental)
{
    public const string FrenchCode = "fr";

    public double Total => French + Other + Unknown + Instrumental;

    /// <summary>Les instrumentaux ne sont pas des chansons : ils sortent du calcul.</summary>
    public double Counted => French + Other + Unknown;

    /// <summary>Part francophone, les langues inconnues comptées comme non francophones.</summary>
    public double? Share => Counted > 0 ? French / Counted : null;

    /// <summary>Part si tous les titres sans langue étaient francophones.</summary>
    public double? HighShare => Counted > 0 ? (French + Unknown) / Counted : null;

    public static LanguageMix Of(string? language) => language switch
    {
        null => new(0, 0, 1, 0),
        MusicRules.Instrumental => new(0, 0, 0, 1),
        FrenchCode => new(1, 0, 0, 0),
        _ => new(0, 1, 0, 0),
    };

    public LanguageMix Scale(double factor) =>
        new(French * factor, Other * factor, Unknown * factor, Instrumental * factor);

    public static LanguageMix operator +(LanguageMix left, LanguageMix right) => new(
        left.French + right.French,
        left.Other + right.Other,
        left.Unknown + right.Unknown,
        left.Instrumental + right.Instrumental);
}

/// <summary>Une playlist telle que la prévision la voit : réglages et langues de ses titres.</summary>
public sealed record RotationEntry(Playlist Playlist, LanguageMix Songs);

/// <summary>
/// Ce que l'AutoDJ d'AzuraCast jouerait en moyenne, sans horloge : parmi les playlists actives à un moment, la
/// chance de chacune est son poids sur la somme des poids, puis chaque titre de la playlist a la même chance.
/// Les playlists programmées passent avant les autres. Écarts, répétitions et directs ne sont pas simulés.
/// </summary>
public static class Rotation
{
    public const int StepMinutes = 15;

    /// <summary>Faux : la playlist joue selon une règle que la prévision ignore.</summary>
    public static bool IsForecast(Playlist playlist) =>
        playlist is { Source: Playlist.SongsSource, Type: Playlist.StandardType }
        && playlist.Options.All(string.IsNullOrEmpty)
        && playlist.Schedule.All(s => !s.LoopOnce && s.StartTime != s.EndTime);

    /// <summary>Titres attendus en moyenne sur ces moments (heure de la station), pour un titre joué.</summary>
    /// <param name="planned">Ce qu'une horloge prévoit à ce moment, à la place de la rotation. Nul : aucune.</param>
    public static LanguageMix Forecast(
        IReadOnlyList<RotationEntry> entries,
        IEnumerable<DateTime> moments,
        Func<DateTime, LanguageMix?>? planned = null)
    {
        var usable = entries
            .Where(e => e.Playlist is { Enabled: true, Jingle: false } && IsForecast(e.Playlist)
                && e.Songs.Total > 0)
            .ToList();
        var sum = default(LanguageMix);
        var count = 0;
        foreach (var moment in moments)
        {
            if (planned?.Invoke(moment) is { } mix)
            {
                sum += mix;
                count++;
                continue;
            }

            var scheduled = usable.Where(e => e.Playlist.Schedule.Any(s => Covers(s, moment))).ToList();
            var active = scheduled.Count > 0
                ? scheduled
                : usable.Where(e => e.Playlist.Schedule.Count == 0).ToList();
            double weights = active.Sum(e => e.Playlist.Weight);
            if (weights <= 0)
            {
                continue;
            }

            foreach (var entry in active)
            {
                sum += entry.Songs.Scale(entry.Playlist.Weight / weights / entry.Songs.Total);
            }

            count++;
        }

        return count == 0 ? default : sum.Scale(1d / count);
    }

    /// <summary>Une plage qui finit avant de commencer passe minuit et appartient à son jour de début.</summary>
    public static bool Covers(PlaylistSchedule schedule, DateTime moment)
    {
        var time = (moment.Hour * 100) + moment.Minute;
        var date = DateOnly.FromDateTime(moment);
        if (schedule.EndTime > schedule.StartTime)
        {
            return time >= schedule.StartTime && time < schedule.EndTime && On(date);
        }

        return (time >= schedule.StartTime && On(date)) || (time < schedule.EndTime && On(date.AddDays(-1)));

        bool On(DateOnly day) =>
            (schedule.Days.Count == 0 || schedule.Days.Contains(QuotaSlot.IsoDay(day)))
            && (schedule.StartDate is not { } from || day >= from)
            && (schedule.EndDate is not { } to || day <= to);
    }
}
