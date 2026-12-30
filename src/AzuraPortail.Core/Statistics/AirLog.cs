using System.Globalization;

namespace AzuraPortail.Core.Statistics;

/// <summary>Champs d'un relevé des titres (PIL-03).</summary>
public static class AirLogField
{
    public const string Date = "date";
    public const string StartTime = "start_time";
    public const string EndTime = "end_time";
    public const string UtcOffset = "utc_offset";
    public const string Title = "title";
    public const string Artist = "artist";
    public const string Composer = "composer";
    public const string Album = "album";
    public const string Genre = "genre";
    public const string Isrc = "isrc";
    public const string Label = "label";
    public const string Duration = "duration";
    public const string TrackLength = "track_length";
    public const string Mode = "mode";
    public const string Cut = "cut";
    public const string Kind = "kind";
    public const string Proof = "proof";
    public const string Missing = "missing";
    public const string Count = "count";
    public const string TotalDuration = "total_duration";

    /// <summary>Texte fixe saisi dans le format : identifiant de la station auprès d'un organisme, par exemple.</summary>
    public const string Text = "text";

    public static readonly IReadOnlyList<string> All =
    [
        Date, StartTime, EndTime, UtcOffset, Title, Artist, Composer, Album, Genre, Isrc, Label, Duration,
        TrackLength, Mode, Cut, Kind, Proof, Missing, Count, TotalDuration, Text,
    ];

    /// <summary>N'ont de sens que pour une diffusion.</summary>
    private static readonly string[] _perPlay = [Date, StartTime, EndTime, UtcOffset, Duration, Mode, Cut, Proof];

    /// <summary>N'ont de sens que pour un cumul par titre.</summary>
    private static readonly string[] _perTitle = [Count, TotalDuration];

    public static bool Fits(string field, string grouping) =>
        All.Contains(field)
        && !(grouping == AirLogGrouping.Title ? _perPlay : _perTitle).Contains(field);
}

public static class AirLogGrouping
{
    /// <summary>Une ligne par diffusion.</summary>
    public const string Play = "play";

    /// <summary>Une ligne par titre, avec le nombre de diffusions et la durée cumulée.</summary>
    public const string Title = "title";
}

public static class AirLogSeparator
{
    public const string Semicolon = "semicolon";
    public const string Comma = "comma";
    public const string Tab = "tab";

    public static char? Of(string? separator) => separator switch
    {
        Semicolon => ';',
        Comma => ',',
        Tab => '\t',
        _ => null,
    };
}

public static class AirLogDateFormat
{
    public const string French = "dmy";
    public const string Iso = "iso";
}

public static class AirLogDurationFormat
{
    /// <summary>« 00:03:25 ».</summary>
    public const string Clock = "clock";

    /// <summary>« 205 ».</summary>
    public const string Seconds = "seconds";
}

/// <param name="Header">Intitulé de la colonne dans le fichier.</param>
/// <param name="Value">Pour <see cref="AirLogField.Text"/> seulement.</param>
public sealed record AirLogColumn(string Field, string Header, string? Value = null);

public sealed record AirLogLayout(
    IReadOnlyList<AirLogColumn> Columns,
    string Grouping,
    string Separator,
    string DateFormat,
    string DurationFormat,
    bool HasHeader)
{
    public const int MaxColumns = 40;

    public const int MaxTextLength = 100;

    public bool IsValid() =>
        Grouping is AirLogGrouping.Play or AirLogGrouping.Title
        && AirLogSeparator.Of(Separator) is not null
        && DateFormat is AirLogDateFormat.French or AirLogDateFormat.Iso
        && DurationFormat is AirLogDurationFormat.Clock or AirLogDurationFormat.Seconds
        && Columns is { Count: > 0 and <= MaxColumns }
        && Columns.All(c => c is not null
            && AirLogField.Fits(c.Field, Grouping)
            && IsText(c.Header)
            && (c.Field == AirLogField.Text ? IsText(c.Value) : c.Value is null));

    private static bool IsText(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= MaxTextLength && !text.Any(char.IsControl);
}

/// <summary>Une diffusion, ou le cumul d'un titre. Heures locales de la station.</summary>
public sealed record AirLogLine
{
    public DateTimeOffset? Start { get; init; }

    public DateTimeOffset? End { get; init; }

    public string Title { get; init; } = string.Empty;

    public string Artist { get; init; } = string.Empty;

    public string Composer { get; init; } = string.Empty;

    public string Album { get; init; } = string.Empty;

    public string Genre { get; init; } = string.Empty;

    public string Isrc { get; init; } = string.Empty;

    public string Label { get; init; } = string.Empty;

    /// <summary>
    /// Temps réel à l'antenne ; cumulé pour un cumul par titre. Nul : titre déclaré que la bibliothèque ne connaît
    /// pas, sa durée est inconnue.
    /// </summary>
    public TimeSpan? Duration { get; init; }

    public TimeSpan? TrackLength { get; init; }

    public bool Live { get; init; }

    public bool Cut { get; init; }

    public bool Dressing { get; init; }

    /// <summary>Déclaré par l'auteur d'une émission enregistrée (QO-15) : sa partie est prouvée, pas lui.</summary>
    public bool Declared { get; init; }

    public int Count { get; init; } = 1;

    public Guid? TrackId { get; init; }
}

/// <summary>Mots écrits dans le fichier.</summary>
public sealed record AirLogWords(
    string Live, string Automation, string Yes, string No, string Music, string Dressing,
    string Proven, string Declared, Func<string, string> FieldName);

/// <summary>Règles du relevé des titres (PIL-03).</summary>
public static class AirLogRules
{
    /// <summary>Sous cette part de sa durée à l'antenne, un titre est marqué coupé (ADR-57).</summary>
    public const double CutShare = 0.8;

    /// <summary>Au-delà, un silence entre deux passages est signalé.</summary>
    public static readonly TimeSpan SilenceThreshold = TimeSpan.FromMinutes(5);

    public static bool IsCut(TimeSpan aired, int expectedMs) =>
        expectedMs > 0 && aired.TotalMilliseconds < expectedMs * CutShare;

    /// <summary>Champs attendus par les organismes et absents de cette ligne.</summary>
    public static IEnumerable<string> Missing(AirLogLine line)
    {
        if (line.Title.Length == 0)
        {
            yield return AirLogField.Title;
        }

        if (line.Artist.Length == 0)
        {
            yield return AirLogField.Artist;
        }

        if (line.Composer.Length == 0)
        {
            yield return AirLogField.Composer;
        }

        if (line.Isrc.Length == 0)
        {
            yield return AirLogField.Isrc;
        }

        if (line.Label.Length == 0)
        {
            yield return AirLogField.Label;
        }
    }

    /// <summary>
    /// Une ligne par titre : même titre de la bibliothèque, sinon mêmes titre, artiste et ISRC. Un passage non
    /// identifié reste seul : rien ne dit que deux inconnus sont le même son.
    /// </summary>
    public static IReadOnlyList<AirLogLine> ByTitle(IEnumerable<AirLogLine> plays) =>
    [
        .. plays
            .Select((line, index) => (Line: line, Key: line.TrackId?.ToString()
                ?? (line.Title.Length == 0
                    ? index.ToString(CultureInfo.InvariantCulture)
                    : $"{line.Title}\n{line.Artist}\n{line.Isrc}".ToUpperInvariant())))
            .GroupBy(p => p.Key, p => p.Line, StringComparer.Ordinal)
            .Select(group => group.First() with
            {
                Start = null,
                End = null,
                Count = group.Count(),
                Duration = group.Aggregate((TimeSpan?)TimeSpan.Zero, (total, line) => total + line.Duration),
            })
            .OrderBy(line => line.Artist, StringComparer.OrdinalIgnoreCase)
            .ThenBy(line => line.Title, StringComparer.OrdinalIgnoreCase),
    ];

    public static string Cell(AirLogColumn column, AirLogLine line, AirLogLayout layout, AirLogWords words) =>
        column.Field switch
        {
            AirLogField.Date => line.Start?.ToString(
                layout.DateFormat == AirLogDateFormat.Iso ? "yyyy-MM-dd" : "dd/MM/yyyy",
                CultureInfo.InvariantCulture) ?? string.Empty,
            AirLogField.StartTime => Time(line.Start),
            AirLogField.EndTime => Time(line.End),
            AirLogField.UtcOffset => line.Start?.ToString("'UTC'zzz", CultureInfo.InvariantCulture) ?? string.Empty,
            AirLogField.Title => line.Title,
            AirLogField.Artist => line.Artist,
            AirLogField.Composer => line.Composer,
            AirLogField.Album => line.Album,
            AirLogField.Genre => line.Genre,
            AirLogField.Isrc => line.Isrc,
            AirLogField.Label => line.Label,
            AirLogField.Duration or AirLogField.TotalDuration =>
                line.Duration is { } aired ? Length(aired, layout.DurationFormat) : string.Empty,
            AirLogField.TrackLength => line.TrackLength is { } length
                ? Length(length, layout.DurationFormat)
                : string.Empty,
            AirLogField.Mode => line.Live ? words.Live : words.Automation,
            AirLogField.Cut => line.Cut ? words.Yes : words.No,
            AirLogField.Kind => line.Dressing ? words.Dressing : words.Music,
            AirLogField.Proof => line.Declared ? words.Declared : words.Proven,
            AirLogField.Missing => string.Join(", ", Missing(line).Select(words.FieldName)),
            AirLogField.Count => line.Count.ToString(CultureInfo.InvariantCulture),
            AirLogField.Text => column.Value ?? string.Empty,
            _ => throw new ArgumentOutOfRangeException(nameof(column), column.Field, "Champ inconnu."),
        };

    /// <summary>Arrondi à la seconde ; les heures dépassent 24 pour un cumul.</summary>
    public static string Length(TimeSpan duration, string format)
    {
        var seconds = (long)Math.Round(duration.TotalSeconds, MidpointRounding.AwayFromZero);
        return format == AirLogDurationFormat.Seconds
            ? seconds.ToString(CultureInfo.InvariantCulture)
            : string.Create(
                CultureInfo.InvariantCulture, $"{seconds / 3600:00}:{seconds / 60 % 60:00}:{seconds % 60:00}");
    }

    private static string Time(DateTimeOffset? instant) =>
        instant?.ToString("HH:mm:ss", CultureInfo.InvariantCulture) ?? string.Empty;
}

/// <summary>Format d'export du relevé créé dans l'interface.</summary>
public sealed class AirLogFormat : StationEntity
{
    public const int MaxNameLength = 80;

    public const int MaxFormats = 30;

    public required string Name { get; set; }

    public required AirLogLayout Layout { get; set; }
}
