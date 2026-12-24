namespace AzuraPortail.Core.Rundowns;

/// <summary>Codes d'erreur stables du conducteur.</summary>
public static class RundownErrors
{
    public const string NotFound = "not_found";
    public const string Invalid = "rundown_invalid";
    public const string Full = "rundown_full";
    public const string Locked = "rundown_line_locked";
    public const string Changed = "rundown_line_changed";
    public const string ScreenFixed = "rundown_screen_fixed";
    public const string ScreenTolerance = "rundown_screen_tolerance";
    public const string Orphan = "rundown_orphan";
}

/// <summary>Ce qu'il faut d'une ligne pour calculer les heures.</summary>
/// <param name="Fixed">Heure imposée, déjà convertie en instant.</param>
/// <param name="Earliest">Écran : pas avant cette heure.</param>
/// <param name="Latest">Écran : dernier instant où il peut commencer.</param>
public readonly record struct TimedLine(
    int DurationSeconds, DateTimeOffset? Fixed = null, DateTimeOffset? Earliest = null, DateTimeOffset? Latest = null);

/// <param name="DriftSeconds">
/// Écart à l'heure imposée : positif en retard, négatif en avance. Nul pour une ligne sans heure imposée.
/// </param>
/// <param name="TooLate">Écran qui commencerait après sa tolérance.</param>
public readonly record struct LineTiming(DateTimeOffset Start, DateTimeOffset End, int? DriftSeconds, bool TooLate);

/// <param name="DriftSeconds">Fin calculée moins fin du créneau : positif en dépassement, négatif en manque.</param>
public readonly record struct RundownTiming(IReadOnlyList<LineTiming> Lines, DateTimeOffset End, int DriftSeconds);

/// <summary>Règles du conducteur (GRI-04). Tout se calcule en instants : les changements d'heure restent justes.</summary>
public static class RundownRules
{
    public const int MaxLines = 300;
    public const int MaxLabelLength = 200;
    public const int MaxNoteLength = 2000;
    public const int MaxDurationSeconds = 4 * 3600;

    /// <summary>Durée d'un verrou sans nouvelle de la page qui le tient.</summary>
    public static readonly TimeSpan LockLease = TimeSpan.FromSeconds(60);

    public static bool IsValidContent(string type, string? label, string? artist, int durationSeconds) =>
        !string.IsNullOrWhiteSpace(label)
        && label.Length <= (type == RundownLineType.Note ? MaxNoteLength : MaxLabelLength)
        && (artist is null || artist.Length <= MaxLabelLength)
        && durationSeconds is >= 0 and <= MaxDurationSeconds;

    public static RundownTiming Compute(DateTimeOffset start, DateTimeOffset end, IEnumerable<TimedLine> lines)
    {
        var cursor = start;
        var timings = new List<LineTiming>();
        foreach (var line in lines)
        {
            int? drift = null;
            if (line.Fixed is { } wanted)
            {
                drift = Seconds(cursor - wanted);
                cursor = Later(cursor, wanted);
            }

            if (line.Earliest is { } earliest)
            {
                cursor = Later(cursor, earliest);
            }

            var finish = cursor.AddSeconds(line.DurationSeconds);
            timings.Add(new(cursor, finish, drift, line.Latest is { } latest && cursor > latest));
            cursor = finish;
        }

        return new(timings, cursor, Seconds(cursor - end));
    }

    /// <summary>
    /// Place d'un écran : la première jointure à partir de son heure. Si elle tombe après sa tolérance, la
    /// précédente : l'écran attend alors son heure.
    /// </summary>
    public static int InsertionIndex(
        DateTimeOffset start, IReadOnlyList<TimedLine> lines, DateTimeOffset dueAt, DateTimeOffset latest)
    {
        var timing = Compute(start, start, lines);
        var cursor = start;
        var index = 0;
        while (index < lines.Count && cursor < dueAt)
        {
            cursor = timing.Lines[index].End;
            index++;
        }

        return cursor > latest && index > 0 ? index - 1 : index;
    }

    private static DateTimeOffset Later(DateTimeOffset first, DateTimeOffset second) => first > second ? first : second;

    private static int Seconds(TimeSpan span) => (int)Math.Round(span.TotalSeconds, MidpointRounding.AwayFromZero);
}
