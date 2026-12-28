namespace AzuraPortail.Core.Archive;

/// <summary>Période de l'archive. Fin exclue.</summary>
public readonly record struct ArchiveSpan(DateTimeOffset Start, DateTimeOffset End);

/// <summary>Fichier disponible et période qu'il couvre.</summary>
public readonly record struct ArchiveSource(Guid Id, DateTimeOffset Start, DateTimeOffset End);

/// <summary>Partie d'un fichier : <paramref name="From"/> et <paramref name="To"/> depuis son début.</summary>
public readonly record struct ArchivePart(Guid Id, TimeSpan From, TimeSpan To);

/// <summary>Règles de l'archive (PIL-04).</summary>
public static class ArchiveRules
{
    public const int DefaultRetentionDays = 90;
    public const int MinRetentionDays = 31;
    public const int MaxRetentionDays = 365;

    /// <summary>En dessous, un écart entre deux fichiers est l'imprécision de la mesure, pas un trou.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(1);

    /// <summary>Durée maximale d'une écoute ou d'un extrait.</summary>
    public static readonly TimeSpan MaxExtract = TimeSpan.FromHours(1);

    /// <summary>Ajouté autour d'un passage autorisé : le flux arrive quelques secondes après le journal.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Fin du fichier commencé à cet instant : l'heure ronde suivante, en UTC, donc sans effet d'un changement
    /// d'heure. Un fichier ouvert juste avant l'heure ronde va jusqu'à la suivante.
    /// </summary>
    public static DateTimeOffset CutAfter(DateTimeOffset start)
    {
        var near = start.AddMinutes(5).UtcTicks;
        return new(near - (near % TimeSpan.TicksPerHour) + TimeSpan.TicksPerHour, TimeSpan.Zero);
    }

    /// <summary>
    /// Morceaux qui couvrent la période, ou nul s'il en manque plus d'une seconde : un extrait ne recolle jamais
    /// deux bouts d'antenne séparés par un trou.
    /// </summary>
    public static IReadOnlyList<ArchivePart>? Cover(IEnumerable<ArchiveSource> sources, ArchiveSpan wanted)
    {
        var parts = new List<ArchivePart>();
        var cursor = wanted.Start;
        foreach (var source in sources.OrderBy(s => s.Start))
        {
            if (source.End <= cursor || source.Start >= wanted.End)
            {
                continue;
            }

            if (source.Start - cursor > Tolerance)
            {
                return null;
            }

            // Deux fichiers qui se suivent sont joints bout à bout, même datés avec un léger écart.
            var follows = parts.Count > 0 && cursor - source.Start <= Tolerance;
            var from = follows || source.Start > cursor ? source.Start : cursor;
            var to = source.End < wanted.End ? source.End : wanted.End;
            parts.Add(new(source.Id, from - source.Start, to - source.Start));
            cursor = to;
        }

        return parts.Count == 0 || wanted.End - cursor > Tolerance ? null : parts;
    }

    /// <summary>
    /// Périodes lisibles d'un seul tenant dans la période voulue. Chaque fichier est coupé avant la réunion : une
    /// période commence et finit toujours sur du son, et <see cref="Cover"/> l'accepte donc.
    /// </summary>
    public static IReadOnlyList<ArchiveSpan> Readable(IEnumerable<ArchiveSpan> files, ArchiveSpan wanted) =>
        Merge(
            files.Select(f => new ArchiveSpan(
                f.Start > wanted.Start ? f.Start : wanted.Start, f.End < wanted.End ? f.End : wanted.End)),
            Tolerance);

    /// <summary>Périodes triées, réunies si elles se touchent ou sont écartées d'au plus <paramref name="join"/>.</summary>
    public static IReadOnlyList<ArchiveSpan> Merge(IEnumerable<ArchiveSpan> spans, TimeSpan join = default)
    {
        var merged = new List<ArchiveSpan>();
        foreach (var span in spans.Where(s => s.End > s.Start).OrderBy(s => s.Start))
        {
            if (merged.Count > 0 && span.Start - merged[^1].End <= join)
            {
                merged[^1] = merged[^1] with { End = span.End > merged[^1].End ? span.End : merged[^1].End };
            }
            else
            {
                merged.Add(span);
            }
        }

        return merged;
    }
}
