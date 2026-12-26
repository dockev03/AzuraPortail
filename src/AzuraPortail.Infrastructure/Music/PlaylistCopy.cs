using System.Globalization;
using AzuraPortail.Core.Music;
using AzuraPortail.Infrastructure.AzuraCast;

namespace AzuraPortail.Infrastructure.Music;

/// <summary>Reporte les réglages lus dans AzuraCast, sans toucher à ceux du portail.</summary>
internal static class PlaylistCopy
{
    public static Playlist New(Guid stationId, AzuraCastPlaylist remote)
    {
        var playlist = new Playlist { StationId = stationId, AzuraCastId = remote.Id, Name = string.Empty };
        Apply(playlist, remote);
        return playlist;
    }

    public static void Apply(Playlist playlist, AzuraCastPlaylist remote)
    {
        playlist.Name = remote.Name.Length <= Playlist.MaxNameLength
            ? remote.Name
            : remote.Name[..Playlist.MaxNameLength];
        playlist.Type = remote.Type;
        playlist.Source = remote.Source;
        playlist.Weight = remote.Weight;
        playlist.Enabled = remote.IsEnabled;
        playlist.Jingle = remote.IsJingle;

        var options = (remote.BackendOptions ?? []).Where(o => !string.IsNullOrEmpty(o)).Select(o => o!).ToList();
        if (!playlist.Options.SequenceEqual(options, StringComparer.Ordinal))
        {
            playlist.Options = options;
        }

        var schedule = (remote.ScheduleItems ?? [])
            .Select(s => new PlaylistSchedule(
                s.StartTime, s.EndTime, [.. s.Days ?? []], Date(s.StartDate), Date(s.EndDate), s.LoopOnce))
            .ToList();
        if (!Same(playlist.Schedule, schedule))
        {
            playlist.Schedule = schedule;
        }
    }

    private static bool Same(List<PlaylistSchedule> before, List<PlaylistSchedule> after) =>
        before.Count == after.Count && before.Zip(after).All(pair =>
            pair.First.Days.SequenceEqual(pair.Second.Days)
            && pair.First with { Days = [] } == pair.Second with { Days = [] });

    private static DateOnly? Date(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
}
