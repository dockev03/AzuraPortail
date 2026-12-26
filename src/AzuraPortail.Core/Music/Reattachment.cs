namespace AzuraPortail.Core.Music;

/// <summary>
/// Un fichier déplacé, ou supprimé puis remis, change d'identifiant dans AzuraCast. Il retrouve son titre
/// seulement si la correspondance est unique des deux côtés.
/// </summary>
public static class Reattachment
{
    private const int IsrcToleranceMs = 2000;
    private const int TagToleranceMs = 1000;

    /// <param name="lost">Titres dont l'identifiant a disparu.</param>
    /// <param name="found">Fichiers inconnus, désignés par un identifiant provisoire.</param>
    /// <returns>Pour chaque fichier rattaché, le titre qu'il reprend.</returns>
    public static IReadOnlyDictionary<Guid, Guid> Match(
        IReadOnlyList<TrackSignature> lost,
        IReadOnlyList<TrackSignature> found)
    {
        var matches = new Dictionary<Guid, Guid>();

        Pass(
            t => MusicRules.NormalizeIsrc(t.Isrc),
            (a, b) => Math.Abs(a.LengthMs - b.LengthMs) <= IsrcToleranceMs);
        Pass(
            t => t.Key.Length == 0 ? null : t.Key,
            (a, b) => Math.Abs(a.LengthMs - b.LengthMs) <= TagToleranceMs && a.Size == b.Size);
        return matches;

        void Pass(Func<TrackSignature, string?> key, Func<TrackSignature, TrackSignature, bool> close)
        {
            var taken = matches.Values.ToHashSet();
            var candidates = lost.Where(t => !taken.Contains(t.Id) && key(t) is not null).ToLookup(key);
            var pairs = found
                .Where(f => !matches.ContainsKey(f.Id) && key(f) is not null)
                .SelectMany(f => candidates[key(f)].Where(t => close(t, f)).Select(t => (File: f.Id, Track: t.Id)))
                .ToList();
            var files = pairs.CountBy(p => p.File).ToDictionary();
            var tracks = pairs.CountBy(p => p.Track).ToDictionary();
            foreach (var (file, track) in pairs.Where(p => files[p.File] == 1 && tracks[p.Track] == 1))
            {
                matches[file] = track;
            }
        }
    }
}
