using AzuraPortail.Core.Plays;

namespace AzuraPortail.Core.Playout;

/// <summary>Ce que le journal prouve pour un son.</summary>
public readonly record struct SoundProof(string Status, TimeSpan Played, bool Interrupted);

public sealed record ItemProof(string Status, bool Interrupted, IReadOnlyList<SoundProof> Sounds);

/// <summary>
/// Compare un élément au journal (ADR-27). Un son coupé par une heure stricte reprend où il en était, sur une
/// seconde ligne non rattachée au plan : les deux morceaux sont additionnés. Deux lectures distinctes du même
/// son ne le sont jamais.
/// </summary>
public static class PlayoutProof
{
    /// <summary>Le contrat du plugin arrondit le début et la fin à la seconde.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Part d'un titre d'horloge ou d'enchaînement qui suffit à le dire diffusé, comptée de son entrée au départ du suivant : les
    /// fondus de la station en rognent une partie (ADR-57 et ADR-58).
    /// </summary>
    public const double MusicShare = 0.8;

    /// <param name="item">Élément jugé.</param>
    /// <param name="journal">Passages autour de l'élément, tous titres compris.</param>
    /// <param name="strictItems">Éléments du journal en heure stricte.</param>
    /// <param name="airedMs">
    /// Durée à l'antenne des titres (par son) selon leurs repères d'aujourd'hui. Ils ont pu changer depuis la
    /// génération : la plus courte des deux compte.
    /// </param>
    public static ItemProof Judge(
        PlayoutItem item, IEnumerable<Play> journal, IReadOnlySet<Guid> strictItems,
        IReadOnlyDictionary<string, int>? airedMs = null)
    {
        List<Play> plays = [.. journal.OrderBy(p => p.StartedAt).ThenBy(p => p.EndedAt)];
        List<Play> h24 = [.. plays.Where(p => p.Origin == PlayOrigin.H24)];
        List<SoundProof> sounds = [.. item.Media.OrderBy(m => m.Position).Select(media => plays
            .Where(p => p.PlanItemId == item.Id && p.MediaPosition == media.Position)
            .Select(play => JudgeSound(
                media, Parts(play, h24, strictItems), item.IsMusic(media),
                airedMs is not null && airedMs.TryGetValue(media.MediaRef, out var aired) ? aired : null))
            .DefaultIfEmpty(new SoundProof(PlayoutStatus.Missed, TimeSpan.Zero, false))
            .OrderByDescending(proof => proof.Status == PlayoutStatus.Aired)
            .ThenByDescending(proof => proof.Played)
            .First())];

        var status = sounds.All(s => s.Status == PlayoutStatus.Aired) ? PlayoutStatus.Aired
            : sounds.All(s => s.Status == PlayoutStatus.Missed) ? PlayoutStatus.Missed
            : PlayoutStatus.Partial;
        return new ItemProof(status, sounds.Any(s => s.Interrupted), sounds);
    }

    private static SoundProof JudgeSound(PlayoutItemMedia media, List<Play> parts, bool isMusic, int? airedMs)
    {
        var played = parts.Aggregate(TimeSpan.Zero, (sum, play) => sum + (play.EndedAt - play.StartedAt));

        // Durée nulle pendant un direct : le son n'a pas été entendu. Sinon, un son très court arrondi à zéro.
        var isHeard = played > TimeSpan.Zero || parts.Any(play => !play.Live);
        var expected = TimeSpan.FromMilliseconds(isMusic ? Math.Min(media.DurationMs, airedMs ?? media.DurationMs) * MusicShare : media.DurationMs);
        var isComplete = isHeard && played >= expected - Tolerance;
        var status = isComplete ? PlayoutStatus.Aired
            : played > TimeSpan.Zero ? PlayoutStatus.Partial
            : PlayoutStatus.Missed;
        return new SoundProof(status, played, parts.Count > 1);
    }

    /// <summary>Le passage et ses autres morceaux, avant et après : le plugin rattache l'un ou l'autre.</summary>
    private static List<Play> Parts(Play play, List<Play> h24, IReadOnlySet<Guid> strictItems)
    {
        List<Play> parts = [play];
        var index = h24.IndexOf(play);
        if (index < 0)
        {
            return parts;
        }

        foreach (var step in (int[])[-1, 1])
        {
            var at = index;
            while (OtherPart(at, step) is { } found)
            {
                parts.Add(h24[found]);
                at = found;
            }
        }

        return parts;

        int? OtherPart(int from, int step)
        {
            var at = from + step;
            while (IsInside(at) && h24[at].PlanItemId is { } id && strictItems.Contains(id))
            {
                at += step;
            }

            // Collé au précédent sans heure stricte entre les deux : c'est une autre lecture.
            return at != from + step && IsInside(at)
                && h24[at].PlanItemId is null && h24[at].MediaRef is not null && h24[at].MediaRef == play.MediaRef
                ? at
                : null;
        }

        bool IsInside(int at) => at >= 0 && at < h24.Count;
    }
}
