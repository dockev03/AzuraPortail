using System.Text.Json;
using AzuraPortail.Api.Devices;
using AzuraPortail.Infrastructure.Devices;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests.Devices;

/// <summary>Le fichier OpenAPI fait foi : le code servi ne doit pas s'en écarter.</summary>
public sealed class StudioContractTests
{
    private const string Prefix = "/api/studio/v1";

    private static readonly JsonElement _contract = Load();

    [Fact]
    public async Task Served_routes_are_exactly_the_ones_not_marked_as_planned()
    {
        await using var factory = new PortalFactory("Host=127.0.0.1;Port=1;Username=nobody");
        var served = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(r => r.RoutePattern.RawText!.StartsWith(Prefix, StringComparison.Ordinal))
            .SelectMany(r => r.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods
                .Select(method => $"{method} {r.RoutePattern.RawText![Prefix.Length..].Replace(":guid", "")}"));

        var promised = _contract.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject()
                .Where(operation => !operation.Value.TryGetProperty("x-status", out _))
                .Select(operation => $"{operation.Name.ToUpperInvariant()} {path.Name}"));

        Assert.Equal(promised.Order(StringComparer.Ordinal), served.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("PairRequest", typeof(StudioEndpoints.PairRequest))]
    [InlineData("PairResponse", typeof(StudioEndpoints.PairResponse))]
    [InlineData("Hello", typeof(StudioEndpoints.HelloResponse))]
    [InlineData("Plan", typeof(StudioPlanView))]
    [InlineData("Plan/items", typeof(StudioPlanItem))]
    [InlineData("Plan/items/media", typeof(StudioPlanMedia))]
    [InlineData("Rundowns", typeof(StudioRundownsView))]
    [InlineData("Rundowns/rundowns", typeof(StudioRundown))]
    [InlineData("Rundowns/rundowns/lines", typeof(StudioRundownLine))]
    [InlineData("Rundowns/rundowns/lines/sound", typeof(StudioRundownSound))]
    [InlineData("State", typeof(StudioEndpoints.StateRequest))]
    [InlineData("State/nowPlaying", typeof(StudioEndpoints.NowPlaying))]
    [InlineData("Play", typeof(StudioEndpoints.PlayRequest))]
    [InlineData("EncoderState", typeof(StudioEndpoints.EncoderStateRequest))]
    [InlineData("Inbox", typeof(StudioEndpoints.InboxView))]
    [InlineData("Inbox/messages", typeof(StudioEndpoints.InboxMessage))]
    [InlineData("Event", typeof(StudioEndpoints.EventRequest))]
    [InlineData("Archive", typeof(StudioArchiveEndpoints.ArchiveView))]
    [InlineData("Archive/spans", typeof(StudioArchiveEndpoints.ArchiveRange))]
    [InlineData("Archive/gaps", typeof(StudioArchiveEndpoints.ArchiveHole))]
    [InlineData("RecordingSlots", typeof(StudioRecordingEndpoints.SlotsView))]
    [InlineData("RecordingSlots/slots", typeof(StudioRecordingEndpoints.SlotView))]
    [InlineData("RecordingDeclaration", typeof(StudioRecordingEndpoints.RecordingRequest))]
    [InlineData("RecordingDeclaration/parts", typeof(StudioRecordingEndpoints.PartRequest))]
    [InlineData("RecordingDeclaration/parts/tracks", typeof(StudioRecordingEndpoints.TrackRequest))]
    [InlineData("RecordingUpload", typeof(StudioRecordingEndpoints.UploadView))]
    [InlineData("Recording", typeof(StudioRecordingEndpoints.RecordingView))]
    [InlineData("Recording/parts", typeof(StudioRecordingEndpoints.PartView))]
    [InlineData("Recording/screens", typeof(StudioRecordingEndpoints.ScreenView))]
    public void Fields_match_the_schema(string schema, Type type)
    {
        var path = schema.Split('/');
        var node = path[1..].Aggregate(
            _contract.GetProperty("components").GetProperty("schemas").GetProperty(path[0]),
            (parent, name) => parent.GetProperty("properties").GetProperty(name) is var child
                && child.TryGetProperty("items", out var items) ? items : child);
        var declared = node.GetProperty("properties").EnumerateObject().Select(p => p.Name);
        var sent = type.GetProperties().Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Name));

        Assert.Equal(declared.Order(StringComparer.Ordinal), sent.Order(StringComparer.Ordinal));
    }

    private static JsonElement Load()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory!.FullName, "AzuraPortail.slnx")))
        {
            directory = directory.Parent;
        }

        using var document = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(directory.FullName, "docs", "api", "studio-v1.openapi.json")));
        return document.RootElement.Clone();
    }
}
