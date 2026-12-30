using AzuraPortail.Core.Plays;

namespace AzuraPortail.Core.Playout;

/// <summary>Ce que le journal prouve pour un son.</summary>
public readonly record struct SoundProof(string Status, TimeSpan Played, bool Interrupted);

public sealed record ItemProof(string Status, bool Interrupted, IReadOnlyList<SoundProof> Sounds);

/// <summary>
/// Compare un élément au journal (ADR-27). Un son coupé par une heure stricte reprend où il en était, sur une
/// seconde ligne non rattachée au plan : les deux morceaux sont additionnés. Deux lectures distinctes du même
/// son ne le sont jamais.
/// Superposé (VT-05, ADR-66), un son n'a de ligne que jusqu'au départ du suivant : AzuraCast la ferme alors.
/// Une émission préparée (VT-08) suit la même règle, voix par voix.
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
    /// <param name="mix">Calage d'un enchaînement superposé. Nul : les sons se suivent.</param>
    public static ItemProof Judge(
        PlayoutItem item, IEnumerable<Play> journal, IReadOnlySet<Guid> strictItems,
        IReadOnlyDictionary<string, int>? airedMs = null, VoiceMix? mix = null)
    {
        List<Play> plays = [.. journal.OrderBy(p => p.StartedAt).ThenBy(p => p.EndedAt)];
        List<Play> h24 = [.. plays.Where(p => p.Origin == PlayOrigin.H24)];
        var mixes = item.Media.Select(m => (m.Position, Mix: m.Mix ?? (item.Media.Count == 3 && m.Position == 1 ? mix : null)))
            .Where(m => m.Mix is not null)
            .ToDictionary(m => m.Position, m => m.Mix!);
        List<SoundProof> sounds = [.. item.Media.OrderBy(m => m.Position).Select(media => plays
            .Where(p => p.PlanItemId == item.Id && p.MediaPosition == media.Position)
            .Select(play =>
            {
                List<Play> parts = Parts(play, h24, strictItems);
                int? aired = airedMs is not null && airedMs.TryGetValue(media.MediaRef, out var found) ? found : null;
                return mixes.TryGetValue(media.Position, out var own)
                    ? JudgeMixedVoice(media, own, parts, plays)
                    : JudgeSound(
                        media, parts, item.IsMusic(media), aired,
                        mixes.GetValueOrDefault(media.Position + 1)?.VoiceLeadMs ?? 0);
            })
            .DefaultIfEmpty(new SoundProof(PlayoutStatus.Missed, TimeSpan.Zero, false))
            .OrderByDescending(proof => proof.Status == PlayoutStatus.Aired)
            .ThenByDescending(proof => proof.Played)
            .First())];
        if (item.Source == PlayoutSource.Show)
        {
            return item.IsRecorded ? JudgeRecording(item, sounds, Pieces(item, plays, strictItems)) : JudgeShow(item, sounds);
        }

        var status = sounds.All(s => s.Status == PlayoutStatus.Aired) ? PlayoutStatus.Aired
            : sounds.All(s => s.Status == PlayoutStatus.Missed) ? PlayoutStatus.Missed
            : PlayoutStatus.Partial;
        return new ItemProof(status, sounds.Any(s => s.Interrupted), sounds);
    }

    /// <summary>
    /// Émission préparée : la liste déborde du créneau exprès. Les titres restés après le dernier son passé sont
    /// annulés, pas manqués. Une voix qui n'est pas passée est toujours manquée.
    /// </summary>
    private static ItemProof JudgeShow(PlayoutItem item, List<SoundProof> sounds)
    {
        var last = sounds.FindLastIndex(s => s.Status != PlayoutStatus.Missed);
        if (last < 0)
        {
            return new(PlayoutStatus.Missed, false, sounds);
        }

        foreach (var media in item.Media.Where(m => m.Position > last && m.AudioVersionId is null))
        {
            sounds[media.Position] = sounds[media.Position] with { Status = PlayoutStatus.Cancelled };
        }

        return new(
            sounds.All(s => s.Status is PlayoutStatus.Aired or PlayoutStatus.Cancelled)
                ? PlayoutStatus.Aired : PlayoutStatus.Partial,
            sounds.Any(s => s.Interrupted), sounds);
    }

    /// <summary>Le créneau est dit plein si la dernière partie entendue finit aussi près de sa fin.</summary>
    private static readonly TimeSpan _slotFull = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Émission enregistrée (PAD-04) : chaque partie se juge en entier. Celles que le créneau n'a pas laissé passer
    /// sont « annulées », pas « manquées », mais l'émission n'est pas dite diffusée pour autant.
    /// </summary>
    private static ItemProof JudgeRecording(
        PlayoutItem item, List<SoundProof> sounds, IReadOnlyDictionary<int, IReadOnlyList<Play>> pieces)
    {
        var last = sounds.FindLastIndex(s => s.Status != PlayoutStatus.Missed);
        if (last < 0)
        {
            return new(PlayoutStatus.Missed, false, sounds);
        }

        if (sounds[last].Status == PlayoutStatus.Aired
            && pieces.GetValueOrDefault(last)?[^1].EndedAt >= item.WindowEnd - _slotFull)
        {
            for (var next = last + 1; next < sounds.Count; next++)
            {
                sounds[next] = sounds[next] with { Status = PlayoutStatus.Cancelled };
            }
        }

        return new(
            sounds.All(s => s.Status == PlayoutStatus.Aired) ? PlayoutStatus.Aired : PlayoutStatus.Partial,
            sounds.Any(s => s.Interrupted), sounds);
    }

    /// <summary>
    /// Morceaux à l'antenne de chaque son entendu, dans l'ordre : une heure stricte coupe un son en deux. Pour un son
    /// entendu deux fois, station redémarrée, c'est la lecture la plus longue.
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<Play>> Pieces(
        PlayoutItem item, IEnumerable<Play> journal, IReadOnlySet<Guid> strictItems)
    {
        List<Play> h24 = [.. journal.Where(p => p.Origin == PlayOrigin.H24)
            .OrderBy(p => p.StartedAt).ThenBy(p => p.EndedAt)];
        return h24.Where(p => p.PlanItemId == item.Id && p.MediaPosition is not null)
            .GroupBy(p => p.MediaPosition!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<Play>)[.. g
                .Select(play => Parts(play, h24, strictItems)).MaxBy(Total)!.OrderBy(p => p.StartedAt)]);
    }

    /// <param name="overlappedMs">Fin du son couverte par le suivant : sa ligne s'arrête d'autant plus tôt.</param>
    private static SoundProof JudgeSound(
        PlayoutItemMedia media, List<Play> parts, bool isMusic, int? airedMs, int overlappedMs)
    {
        var played = Total(parts);
        var length = isMusic ? Math.Min(media.DurationMs, airedMs ?? media.DurationMs) : media.DurationMs;
        var expected = TimeSpan.FromMilliseconds(Math.Max(0, length - overlappedMs) * (isMusic ? MusicShare : 1));
        return Proof(IsHeard(parts) && played >= expected - Tolerance, played, parts.Count > 1);
    }

    /// <summary>
    /// Voix superposée : sa ligne s'arrête au départ du titre suivant, sous lequel elle continue. Elle est diffusée
    /// en entier si sa ligne atteint ce départ, que le suivant s'enchaîne sans trou et dure au moins ce qui reste de
    /// voix. Une ligne aussi longue que la voix suffit : les trois sons sont alors passés à la suite.
    /// </summary>
    private static SoundProof JudgeMixedVoice(PlayoutItemMedia voice, VoiceMix mix, List<Play> parts, List<Play> plays)
    {
        var played = Total(parts);
        var duration = TimeSpan.FromMilliseconds(voice.DurationMs);
        var isWhole = IsHeard(parts) && played >= duration - Tolerance;
        var under = TimeSpan.FromMilliseconds(mix.NextLeadMs);
        var untilNext = TimeSpan.FromMilliseconds(
            Math.Min(voice.DurationMs, Math.Max(mix.VoiceLeadMs, voice.DurationMs - mix.NextLeadMs)));
        var end = parts.Max(p => p.EndedAt);
        var next = plays.FirstOrDefault(p => p.PlanItemId == parts[0].PlanItemId && p.MediaPosition == voice.Position + 1
            && (p.StartedAt - end).Duration() <= Tolerance);
        var isUnderNext = !isWhole && next is not null && IsHeard(parts) && played >= untilNext - Tolerance
            && next.EndedAt - next.StartedAt >= under - Tolerance;
        if (isUnderNext)
        {
            // Entendue : sa ligne, plus la fin passée sous le titre suivant.
            played = TimeSpan.FromTicks(Math.Min(duration.Ticks, (played + under).Ticks));
        }

        return Proof(isWhole || isUnderNext, played, parts.Count > 1);
    }

    private static TimeSpan Total(List<Play> parts) =>
        parts.Aggregate(TimeSpan.Zero, (sum, play) => sum + (play.EndedAt - play.StartedAt));

    // Durée nulle pendant un direct : le son n'a pas été entendu. Sinon, un son très court arrondi à zéro.
    private static bool IsHeard(List<Play> parts) => Total(parts) > TimeSpan.Zero || parts.Any(play => !play.Live);

    private static SoundProof Proof(bool isComplete, TimeSpan played, bool interrupted) => new(
        isComplete ? PlayoutStatus.Aired : played > TimeSpan.Zero ? PlayoutStatus.Partial : PlayoutStatus.Missed,
        played, interrupted);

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
