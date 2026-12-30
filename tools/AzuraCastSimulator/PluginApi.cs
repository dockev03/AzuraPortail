using System.Globalization;
using AzuraPortail.Infrastructure.AzuraCast;

namespace AzuraCastSimulator;

/// <summary>Contrat docs/api/plugin-azuracast.md.</summary>
public static class PluginApi
{
    public static void MapPluginApi(this IEndpointRouteBuilder routes, int stationId)
    {
        var group = routes.MapGroup($"/api/station/{stationId}/portail");

        group.MapGet("/health", (SimStation station) => station.Read(s =>
            new PluginHealth("simulateur", "0.24.3", s.Revision, ["plan", "plays", "strict", "items", "queue", "audience", "voice_track", "voice_chain", "show", "recorded_show"], s.AutoCue, s.Audience.Settings, s.Shows())));

        group.MapPut("/plan", (BroadcastPlan plan, SimStation station) =>
        {
            station.Write(s => s.PutPlan(plan));
            return Results.NoContent();
        });

        group.MapPut("/plan/items/{id:guid}", (Guid id, PlanItem item, SimStation station) =>
        {
            if (id != item.Id)
            {
                throw new SimException(400, "invalid_plan", "Identifiant différent de celui de l'adresse.");
            }

            station.Write(s => s.PutItem(item));
            return Results.NoContent();
        });

        group.MapDelete("/plan/items/{id:guid}", (Guid id, SimStation station) =>
        {
            station.Write(s => s.DeleteItem(id));
            return Results.NoContent();
        });

        group.MapGet("/queue", (SimStation station) => station.Read(s => s.Upcoming()));

        group.MapPost("/audience", (AudienceRequest request, SimStation station) =>
            station.Read(s => s.Audience.Measure(request.Windows, s.Clock.Now)));

        group.MapGet("/plays", (SimStation station, string? after, int limit = AzuraCastPluginClient.MaxPlays) =>
        {
            long cursor = 0;
            if (after is not null && !long.TryParse(after, CultureInfo.InvariantCulture, out cursor))
            {
                throw new SimException(400, "invalid_cursor", "Curseur illisible.");
            }

            return station.Read(s => s.Plays(cursor, Math.Clamp(limit, 1, AzuraCastPluginClient.MaxPlays)));
        });
    }
}
