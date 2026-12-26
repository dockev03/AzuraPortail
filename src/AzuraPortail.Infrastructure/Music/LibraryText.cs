using AzuraPortail.Core.Music;

namespace AzuraPortail.Infrastructure.Music;

internal static class LibraryText
{
    public static string Search(Track track) => MusicRules.Words($"{track.Artist} {track.Title} {track.Album}");

    /// <summary>Nom d'un titre dans le journal.</summary>
    public static string Label(Track track)
    {
        var label = track.Artist.Length == 0 ? track.Title : $"{track.Artist} - {track.Title}";
        label = label.Length == 0 ? track.Path : label;
        return label.Length <= 254 ? label : label[..254];
    }
}
