namespace AzuraPortail.Core.Music;

/// <summary>Ce qu'il faut d'un titre pour le comparer à d'autres.</summary>
public sealed record TrackSignature(Guid Id, string? Isrc, string Artist, string Title, int LengthMs, long Size)
{
    /// <summary>Vide si le titre ou l'artiste manque : rien n'est déduit d'un tag absent.</summary>
    public string Key
    {
        get
        {
            var artist = MusicRules.Fold(Artist);
            var title = MusicRules.Fold(Title);
            return artist.Length == 0 || title.Length == 0 ? string.Empty : $"{artist}\n{title}";
        }
    }
}

/// <summary>
/// Doublons signalés (MUS-01) : même ISRC, ou mêmes artiste et titre à 5 s de durée près. Une version courte
/// et une version longue ne sont pas des doublons.
/// </summary>
public static class Duplicates
{
    public const int LengthToleranceMs = 5000;

    /// <summary>Pour chaque titre qui a des doublons, la liste des autres.</summary>
    public static IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> Find(IEnumerable<TrackSignature> tracks)
    {
        var all = tracks.ToList();
        var found = new Dictionary<Guid, HashSet<Guid>>();

        foreach (var group in all.GroupBy(t => MusicRules.NormalizeIsrc(t.Isrc))
            .Where(g => g.Key is not null && g.Count() > 1))
        {
            var ids = group.Select(t => t.Id).ToList();
            foreach (var id in ids)
            {
                Others(id).UnionWith(ids.Where(other => other != id));
            }
        }

        foreach (var group in all.GroupBy(t => t.Key).Where(g => g.Key.Length > 0 && g.Count() > 1))
        {
            var sorted = group.OrderBy(t => t.LengthMs).ToList();
            for (var i = 0; i < sorted.Count; i++)
            {
                for (var j = i + 1; j < sorted.Count && sorted[j].LengthMs - sorted[i].LengthMs <= LengthToleranceMs; j++)
                {
                    Others(sorted[i].Id).Add(sorted[j].Id);
                    Others(sorted[j].Id).Add(sorted[i].Id);
                }
            }
        }

        return found.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<Guid>)[.. pair.Value.Order()]);

        HashSet<Guid> Others(Guid id) => found.TryGetValue(id, out var set) ? set : found[id] = [];
    }
}
