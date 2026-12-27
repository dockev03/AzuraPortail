namespace AzuraCastSimulator;

/// <summary>Commandes du simulateur, sans authentification : poste de développement seulement.</summary>
public static class ControlApi
{
    public static void MapControlApi(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/_sim");

        group.MapGet("/state", (SimStation station, SimFailure failure) => station.Read(s => new
        {
            now = s.Clock.Now,
            speed = s.Clock.Speed,
            live = s.IsLive,
            revision = s.Revision,
            current = s.Current?.Media.Path,
            failure = failure.Status,
        }));

        group.MapPost("/clock", (ClockCommand command, SimStation station) =>
        {
            if (command.Speed is < 0 or > 1000 || command.AdvanceSeconds is < 0 or > 604_800)
            {
                return Results.BadRequest();
            }

            station.Write(s =>
            {
                s.Clock.Speed = command.Speed ?? s.Clock.Speed;
                s.Clock.Advance(TimeSpan.FromSeconds(command.AdvanceSeconds ?? 0));
            });
            return Results.NoContent();
        });

        group.MapPost("/live", (LiveCommand command, SimStation station) =>
        {
            station.Write(s => s.SetLive(command.Live, command.Streamer ?? "Studio"));
            return Results.NoContent();
        });

        group.MapPost("/media", (MediaCommand command, SimStation station) =>
            station.Read(s => s.Library.Add(command.Path, command.LengthSeconds)));

        group.MapPost("/autocue", (AutoCueCommand command, SimStation station) =>
        {
            station.Write(s => s.AutoCue = command.Enabled);
            return Results.NoContent();
        });

        // Statistiques d'AzuraCast : « all », « no_ip » ou « none », et conservation en jours.
        group.MapPost("/audience", (AudienceCommand command, SimStation station) =>
        {
            if (command.Level is not (null or "all" or "no_ip" or "none") || command.KeepDays is < 0)
            {
                return Results.BadRequest();
            }

            station.Write(s => s.Audience.Settings = new(
                command.Level ?? s.Audience.Settings.Level, command.KeepDays ?? s.Audience.Settings.KeepDays));
            return Results.NoContent();
        });

        // Bibliothèque : retirer un son, ou le déplacer sur le disque (nouvel identifiant).
        group.MapPost("/media/remove", (RemoveCommand command, SimStation station) =>
            station.Read(s => s.Library.Remove(command.Path)) ? Results.NoContent() : Results.NotFound());
        group.MapPost("/media/move", (MoveCommand command, SimStation station) =>
            station.Read(s => s.Library.Move(command.From, command.To)) ? Results.NoContent() : Results.NotFound());

        // Panne : « status » nul et « delaySeconds » nul rétablissent le service.
        group.MapPost("/failure", (FailureCommand command, SimFailure failure) =>
        {
            failure.Status = command.Status;
            failure.Delay = TimeSpan.FromSeconds(command.DelaySeconds ?? 0);
            return Results.NoContent();
        });

        // Flux public : « ok », « fallback » (Liquidsoap arrêté, Icecast diffuse son repli) ou « down ».
        group.MapPost("/stream", (StreamCommand command, SimFailure failure) =>
        {
            if (!Enum.TryParse<StreamState>(command.State, ignoreCase: true, out var state))
            {
                return Results.BadRequest();
            }

            failure.Stream = state;
            return Results.NoContent();
        });
    }

    private sealed record AudienceCommand(string? Level, int? KeepDays);

    private sealed record AutoCueCommand(bool Enabled);

    private sealed record StreamCommand(string? State);

    private sealed record ClockCommand(double? Speed, double? AdvanceSeconds);

    private sealed record LiveCommand(bool Live, string? Streamer);

    private sealed record MediaCommand(string Path, double LengthSeconds);

    private sealed record RemoveCommand(string Path);

    private sealed record MoveCommand(string From, string To);

    private sealed record FailureCommand(int? Status, double? DelaySeconds);
}
