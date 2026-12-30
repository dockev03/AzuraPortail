namespace AzuraPortail.Core.Recordings;

/// <summary>Une partie prête à passer.</summary>
/// <param name="AdBreakAfter">Une coupure la suit.</param>
public sealed record AiringPart(TimeSpan Duration, bool AdBreakAfter);

/// <summary>Un écran, ou une chronique, prévu autour de l'émission.</summary>
/// <param name="EarliestAt">Avant cette heure il ne peut pas être avancé : tolérance, ou plage interdite.</param>
/// <param name="LatestAt">Dernier instant où il peut commencer.</param>
public sealed record AiringScreen(
    Guid Id, bool IsAd, DateTimeOffset DueAt, DateTimeOffset EarliestAt, DateTimeOffset LatestAt, TimeSpan Duration);

/// <summary>Élément qui passe à une coupure.</summary>
/// <param name="After">Rang de la partie qu'il suit, à partir de 0. -1 : juste avant la première.</param>
/// <param name="NotBefore">Plus tôt, AzuraCast ne le joue pas : l'émission a commencé trop en avance.</param>
/// <param name="At">Heure estimée.</param>
public sealed record AiringBreak(int After, Guid ItemId, DateTimeOffset NotBefore, DateTimeOffset At);

/// <summary>Déroulé d'une émission enregistrée (PAD-04), estimé avant la diffusion puis gardé avec elle.</summary>
/// <param name="PartsAt">Heure estimée de chaque partie. Nulle : le créneau sera fini, elle ne passera pas.</param>
/// <param name="EndsAt">Fin estimée de la dernière partie qui passe. Peut dépasser le créneau.</param>
/// <param name="Unplaced">Écrans et chroniques sans coupure assez proche : ils ne passent pas pendant l'émission.</param>
public sealed record AiringPlan(
    IReadOnlyList<AiringBreak> Breaks, IReadOnlyList<DateTimeOffset?> PartsAt, DateTimeOffset EndsAt,
    IReadOnlyList<Guid> Unplaced)
{
    /// <summary>
    /// Place chaque écran sur la coupure libre la plus proche de son heure, avant ou après (QO-17, ADR-84). Le début
    /// et la fin de l'émission sont toujours des coupures. Une coupure prend un écran, et une chronique en plus.
    /// </summary>
    public static AiringPlan Make(
        IReadOnlyList<AiringPart> parts, DateTimeOffset start, DateTimeOffset end, IEnumerable<AiringScreen> screens)
    {
        var placed = new List<(int After, AiringScreen Screen)>();
        var unplaced = new List<Guid>();
        foreach (var screen in screens.OrderByDescending(s => s.IsAd).ThenBy(s => s.DueAt).ThenBy(s => s.Id))
        {
            var (joints, times) = Walk(parts, start, end, placed);
            if (screen.DueAt >= times.EndsAt && parts.Count > 0)
            {
                continue; // Dû après l'émission : l'AutoDJ le passe à son heure.
            }

            var free = joints
                .Where(j => j.At >= screen.EarliestAt && j.At <= screen.LatestAt
                    && (j.IsEdge || !placed.Exists(p => p.After == j.After && p.Screen.IsAd == screen.IsAd)))
                .OrderBy(j => (j.At - screen.DueAt).Duration()).ThenBy(j => j.At)
                .ToList();
            if (free.Count == 0)
            {
                unplaced.Add(screen.Id);
                continue;
            }

            placed.Add((free[0].After, screen));
        }

        // Un écran placé ensuite a pu en retarder un autre au-delà de sa limite.
        while (true)
        {
            var (_, at) = Walk(parts, start, end, placed);
            var late = placed.FindIndex(p => !at.Screens.TryGetValue(p.Screen.Id, out var time) || time > p.Screen.LatestAt);
            if (late < 0)
            {
                return new(
                    [.. placed.Where(p => at.Screens[p.Screen.Id] < end)
                        .OrderBy(p => at.Screens[p.Screen.Id])
                        .Select(p => new AiringBreak(p.After, p.Screen.Id, p.Screen.EarliestAt, at.Screens[p.Screen.Id]))],
                    at.Parts, at.EndsAt, unplaced);
            }

            unplaced.Add(placed[late].Screen.Id);
            placed.RemoveAt(late);
        }
    }

    public static bool IsSame(AiringPlan? left, AiringPlan? right) =>
        ReferenceEquals(left, right)
        || (left is not null && right is not null && left.EndsAt == right.EndsAt && left.Breaks.SequenceEqual(right.Breaks)
            && left.PartsAt.SequenceEqual(right.PartsAt) && left.Unplaced.SequenceEqual(right.Unplaced));

    /// <summary>Déroule l'émission. Rien ne commence après la fin du créneau, la partie en cours se termine.</summary>
    private static (List<Joint> Joints, Times At) Walk(
        IReadOnlyList<AiringPart> parts, DateTimeOffset start, DateTimeOffset end,
        List<(int After, AiringScreen Screen)> placed)
    {
        var joints = new List<Joint>();
        var screens = new Dictionary<Guid, DateTimeOffset>();
        var times = new List<DateTimeOffset?>();
        var (at, endsAt) = (start, start);
        for (var next = 0; next <= parts.Count; next++)
        {
            foreach (var (_, screen) in placed.Where(p => p.After == next - 1)
                .OrderByDescending(p => p.Screen.IsAd).ThenBy(p => p.Screen.DueAt))
            {
                screens[screen.Id] = at;
                at += screen.Duration;
            }

            // Le créneau fini, l'émission s'arrête là : la coupure est la dernière, prise par l'AutoDJ.
            var isLast = next == parts.Count || at >= end;
            if (isLast || next == 0 || parts[next - 1].AdBreakAfter)
            {
                joints.Add(new(next - 1, at, IsEdge: next == 0 || isLast));
            }

            if (isLast)
            {
                break;
            }

            times.Add(at);
            at += parts[next].Duration;
            endsAt = at;
        }

        while (times.Count < parts.Count)
        {
            times.Add(null);
        }

        return (joints, new(screens, times, endsAt));
    }

    private readonly record struct Joint(int After, DateTimeOffset At, bool IsEdge);

    private sealed record Times(
        Dictionary<Guid, DateTimeOffset> Screens, List<DateTimeOffset?> Parts, DateTimeOffset EndsAt);
}

/// <summary>Pourquoi une émission enregistrée ne part pas. L'AutoDJ garde alors le créneau.</summary>
public static class RecordingHold
{
    /// <summary>Le créneau n'est plus dans la grille.</summary>
    public const string Slot = "slot";

    /// <summary>Aucune partie prête.</summary>
    public const string Empty = "empty";

    /// <summary>Plugin AzuraCast trop ancien.</summary>
    public const string Plugin = "plugin";
}

/// <summary>
/// Titre déclaré par l'auteur, dans une partie dont le passage est prouvé (QO-15, ADR-84). Rangé à part du journal :
/// ce n'est jamais une preuve de diffusion du titre lui-même.
/// </summary>
public sealed class DeclaredTrack : StationEntity
{
    public required Guid PlayoutItemId { get; init; }

    public required Guid RecordingTrackId { get; init; }

    /// <summary>Heure du passage de la partie, plus la position saisie.</summary>
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>Fin prouvée de la partie : le titre n'a pas pu être entendu au-delà.</summary>
    public required DateTimeOffset PartEndedAt { get; init; }

    public required string Title { get; init; }

    public string? Artist { get; init; }

    /// <summary>Durée mesurée par le studio, voir <see cref="RecordingTrack.DurationMs"/>.</summary>
    public int? DurationMs { get; init; }

    public string? Isrc { get; init; }

    /// <summary>
    /// Instant réel d'une position dans une partie. Coupée par une heure stricte, elle a repris plus tard : ses
    /// morceaux se suivent. Nul : cette position n'est pas passée à l'antenne.
    /// </summary>
    public static DateTimeOffset? At(
        IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> pieces, TimeSpan offset)
    {
        foreach (var (start, end) in pieces.OrderBy(p => p.Start))
        {
            if (offset < end - start)
            {
                return start + offset;
            }

            offset -= end - start;
        }

        return null;
    }
}
