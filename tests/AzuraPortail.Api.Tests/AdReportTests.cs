using System.Net;
using System.Text;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.Archive;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Justificatif (PUB-09). Mercredi 10 juin 2026 : 7h à Paris = 5h UTC.</summary>
public sealed class AdReportTests
{
    private const int FrameLength = 417;

    private const double FrameSeconds = 1152 / 44100d;

    private static readonly DateTimeOffset _seven = new(2026, 6, 10, 5, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_proven_airings_are_listed_with_who_was_connected()
    {
        await using var world = await World.StartAsync();
        var h24 = await world.AirAsync(0, AdPlacementStatus.Aired, PlayOrigin.H24, listeners: 12);
        var live = await world.AirAsync(3600, AdPlacementStatus.Aired, PlayOrigin.Studio);
        var unseen = await world.AirAsync(7200, AdPlacementStatus.Aired, PlayOrigin.Studio);
        await world.AirAsync(10800, AdPlacementStatus.Missed, PlayOrigin.H24);
        await world.AirAsync(14400, AdPlacementStatus.MadeGood, PlayOrigin.H24);
        await world.AirAsync(18000, AdPlacementStatus.Planned, PlayOrigin.H24);
        await world.SampleAsync(5, 30, live: false, recorder: true);
        await world.SampleAsync(3610, 8, live: true, recorder: true);
        await world.SampleAsync(7200, 9, live: false, recorder: false); // AzuraCast ne voit pas le direct.
        await world.ArchiveAsync(-60, 90);
        await world.ArchiveAsync(3540, 3690);
        await world.ArchiveAsync(7140, 7290);

        var report = await (await world.SalesAsync()).JsonAsync(world.Url);

        Assert.Equal(2, report.GetProperty("missed").GetInt32());
        Assert.Equal(1, report.GetProperty("madeGood").GetInt32());
        Assert.Equal(3, report.GetProperty("aired").GetInt32());
        var lines = report.GetProperty("lines").EnumerateArray().ToList();
        Assert.Equal([h24, live, unseen], lines.Select(l => l.GetProperty("placementId").GetGuid()));
        Assert.Equal("2026-06-10T07:00:00+02:00", lines[0].GetProperty("start").GetString());
        Assert.Equal(11, lines[0].GetProperty("listeners").GetInt32()); // Sans l'enregistreur.
        Assert.Equal(7, lines[1].GetProperty("listeners").GetInt32());
        Assert.Equal(JsonValueKind.Null, lines[2].GetProperty("listeners").ValueKind);
        Assert.Equal([true, true, false], lines.Select(l => l.GetProperty("hasExtract").GetBoolean()));
    }

    [Fact]
    public async Task A_sales_person_hears_only_the_proven_airings_of_a_campaign()
    {
        await using var world = await World.StartAsync();
        var proven = await world.AirAsync(300, AdPlacementStatus.Aired, PlayOrigin.H24);
        var missed = await world.AirAsync(900, AdPlacementStatus.Missed, PlayOrigin.H24);
        var purged = await world.AirAsync(1800, AdPlacementStatus.Aired, PlayOrigin.H24);
        await world.ArchiveAsync(200, 1000);
        var sales = await world.SalesAsync();

        var listened = await sales.GetAsync(world.Audio(proven));
        Assert.Equal(HttpStatusCode.OK, listened.StatusCode);
        // 20 s de spot et 10 s de marge de chaque côté.
        Assert.Equal(40, (await listened.Content.ReadAsByteArrayAsync(Token)).Length / FrameLength * FrameSeconds, 0.3);
        Assert.Equal(HttpStatusCode.NotFound, (await sales.GetAsync(world.Audio(missed))).StatusCode);
        Assert.Equal(ApiErrors.ArchiveGap, await PortalClient.CodeAsync(await sales.GetAsync(world.Audio(purged))));
        Assert.Equal(HttpStatusCode.NotFound, (await sales.GetAsync(
            $"/api/campaigns/{Guid.NewGuid()}/report/passages/{proven}/audio")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await sales.GetAsync(
            "/api/archive/audio?from=2026-06-10T05:05:00Z&to=2026-06-10T05:05:30Z")).StatusCode);
        Assert.Equal(0, await world.AuditCountAsync(AuditActions.ArchiveExtracted));

        var extract = await sales.GetAsync(world.Audio(proven) + "?download=true");
        Assert.Equal("passage-2026-06-10_07h05m00.mp3", extract.Content.Headers.ContentDisposition!.FileNameStar);
        Assert.Equal(1, await world.AuditCountAsync(AuditActions.ArchiveExtracted));
    }

    [Fact]
    public async Task The_report_is_exported_in_csv_and_pdf_and_audited()
    {
        await using var world = await World.StartAsync();
        for (var i = 0; i < 40; i++)
        {
            await world.AirAsync(i * 100, AdPlacementStatus.Aired, PlayOrigin.H24);
        }

        var sales = await world.SalesAsync();

        var csv = await sales.GetAsync(world.Url + "/csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var rows = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync(Token))
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(41, rows.Length);
        Assert.Equal("10/06/2026;07:00:00;UTC+02:00;Pain chaud;1;20,0;H24;non disponible", rows[1]);

        var pdf = await sales.GetAsync(world.Url + "/pdf");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        var bytes = await pdf.Content.ReadAsByteArrayAsync(Token);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Contains("/Count 2", Encoding.Latin1.GetString(bytes), StringComparison.Ordinal);
        Assert.Equal(2, await world.AuditCountAsync(AuditActions.CampaignReportExported));
    }

    [Theory]
    [InlineData(Role.StationManager, HttpStatusCode.OK)]
    [InlineData(Role.Host, HttpStatusCode.Forbidden)]
    [InlineData(Role.Contributor, HttpStatusCode.Forbidden)]
    [InlineData(Role.Editor, HttpStatusCode.Forbidden)]
    [InlineData(Role.MusicProgrammer, HttpStatusCode.Forbidden)]
    public async Task The_report_follows_the_rights_on_campaigns(Role role, HttpStatusCode expected)
    {
        await using var world = await World.StartAsync();
        var proven = await world.AirAsync(300, AdPlacementStatus.Aired, PlayOrigin.H24);
        await world.ArchiveAsync(200, 400);
        await world.Host.AddUserAsync("x@example.test", otp: role == Role.StationManager, new Grant(role, null));
        var client = await world.Host.SignInAsync("x@example.test");

        foreach (var url in new[] { world.Url, world.Url + "/csv", world.Url + "/pdf", world.Audio(proven) })
        {
            Assert.Equal(expected, (await client.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await world.Host.Client().GetAsync(url)).StatusCode);
        }
    }

    /// <summary>Une campagne et un écran passé par ligne, écrits comme l'envoi et les preuves les laissent.</summary>
    private sealed class World(PortalHost host) : IAsyncDisposable
    {
        private Guid _station;
        private Guid _user;
        private Guid _campaign;
        private Guid _spot;
        private Guid _version;
        private Guid _template;
        private Guid _jingle;
        private bool _hasSales;

        public PortalHost Host => host;

        public string Url => $"/api/campaigns/{_campaign}/report";

        public string Audio(Guid placement) => $"{Url}/passages/{placement}/audio";

        public static async Task<World> StartAsync()
        {
            var world = new World(await PortalHost.StartAsync());
            world._user = await world.Host.AddUserAsync("saisie@example.test", otp: false, new Grant(Role.Sales, null));
            await world.Host.WithDbAsync(async db =>
            {
                var station = world._station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
                var asset = new AudioAsset
                {
                    StationId = station,
                    OwnerId = world._user,
                    Kind = AudioKind.Spot,
                    Title = "Pain chaud",
                    Status = AudioStatus.Ready,
                };
                var version = new AudioVersion
                {
                    AssetId = asset.Id,
                    Number = 1,
                    Origin = AudioOrigin.Upload,
                    FileId = Guid.NewGuid(),
                    OriginalName = "a.wav",
                    SizeBytes = 1,
                    DurationMs = 20_000,
                };
                var advertiser = new Advertiser { StationId = station, Name = "Fournil", Sector = "other" };
                var campaign = new Campaign
                {
                    StationId = station,
                    AdvertiserId = advertiser.Id,
                    Name = "Été",
                    StartDate = new(2026, 6, 1),
                    EndDate = new(2026, 6, 30),
                    PlannedAirings = 60,
                    Priority = 3,
                    Status = CampaignStatus.Approved,
                    SubmittedById = world._user,
                };
                var spot = new Spot
                {
                    StationId = station,
                    CampaignId = campaign.Id,
                    AudioAssetId = asset.Id,
                    Status = SpotStatus.Approved,
                    ApprovedVersionId = version.Id,
                    SubmittedById = world._user,
                };
                var template = new AdBreakTemplate
                {
                    StationId = station,
                    Name = "Écran",
                    Days = 127,
                    Time = new(7, 0),
                    Mode = "soft",
                    ToleranceMinutes = 5,
                    MaxSeconds = 60,
                    OpeningJingleId = asset.Id,
                    ClosingJingleId = asset.Id,
                };
                db.AddRange(asset, version, advertiser, campaign, spot, template);
                await db.SaveChangesAsync(Token);
                (world._campaign, world._spot, world._version, world._template, world._jingle) =
                    (campaign.Id, spot.Id, version.Id, template.Id, asset.Id);
            });
            return world;
        }

        public async Task<PortalClient> SalesAsync()
        {
            if (!_hasSales)
            {
                await host.AddUserAsync("vente@example.test", otp: false, new Grant(Role.Sales, null));
                _hasSales = true;
            }

            return await host.SignInAsync("vente@example.test");
        }

        /// <summary>Un écran à <paramref name="at"/> secondes après 7h, avec sa preuve sauf s'il est prévu.</summary>
        public async Task<Guid> AirAsync(int at, string status, string origin, int? listeners = null)
        {
            var id = Guid.Empty;
            await host.WithDbAsync(async db =>
            {
                var due = _seven.AddSeconds(at);
                var item = new PlayoutItem
                {
                    StationId = _station,
                    Source = PlayoutSource.AdBreak,
                    Label = "Écran",
                    DueAt = due,
                    WindowEnd = due.AddMinutes(5),
                    Mode = PlayoutMode.Soft,
                    Priority = 1,
                    Status = PlayoutStatus.Aired,
                };
                item.Media.Add(new()
                {
                    Position = 0,
                    MediaRef = "spot",
                    Title = "Pain chaud",
                    DurationMs = 20_000,
                    AudioVersionId = _version,
                });
                var screen = new AdBreak
                {
                    StationId = _station,
                    TemplateId = _template,
                    Date = new DateOnly(2026, 1, 1).AddDays(at),
                    Name = "Écran",
                    DueAt = due,
                    WindowEnd = due.AddMinutes(5),
                    Mode = "soft",
                    MaxSeconds = 60,
                    OpeningJingleId = _jingle,
                    ClosingJingleId = _jingle,
                    PlayoutItemId = item.Id,
                };
                var placement = new AdPlacement
                {
                    AdBreakId = screen.Id,
                    Position = 0,
                    CampaignId = _campaign,
                    SpotId = _spot,
                    DurationMs = 20_000,
                    AudioVersionId = _version,
                    Status = status,
                    PlayedMs = 20_000,
                };
                db.AddRange(item, screen, placement);
                if (status != AdPlacementStatus.Planned)
                {
                    db.Add(new Play
                    {
                        StationId = _station,
                        EventId = Guid.NewGuid().ToString(),
                        Origin = origin,
                        StartedAt = due,
                        EndedAt = due.AddSeconds(20),
                        PlanItemId = item.Id,
                        MediaPosition = 0,
                        Listeners = listeners,
                        Live = origin == PlayOrigin.Studio,
                    });
                }

                await db.SaveChangesAsync(Token);
                id = placement.Id;
            });
            return id;
        }

        public Task SampleAsync(int at, int listeners, bool live, bool recorder) =>
            host.WithDbAsync(async db =>
            {
                db.ListenerSamples.Add(new()
                {
                    StationId = _station,
                    At = _seven.AddSeconds(at),
                    Listeners = listeners,
                    Live = live,
                    Recorder = recorder,
                });
                await db.SaveChangesAsync(Token);
            });

        /// <summary>Un fichier de trames muettes, avec sa ligne.</summary>
        public async Task ArchiveAsync(int from, int to)
        {
            var frame = new byte[FrameLength];
            (frame[0], frame[1], frame[2]) = (0xFF, 0xFB, 0x90);
            var count = (int)((to - from) / FrameSeconds);
            var start = _seven.AddSeconds(from);
            await using (var file = File.Create(host.Services.GetRequiredService<ArchiveStorage>().PathOf(start)))
            {
                for (var i = 0; i < count; i++)
                {
                    await file.WriteAsync(frame, Token);
                }
            }

            await host.WithDbAsync(async db =>
            {
                db.ArchiveHours.Add(new()
                {
                    StationId = _station,
                    StartedAt = start,
                    DurationMs = (long)(count * FrameSeconds * 1000),
                    Sha256 = new string('0', 64),
                });
                await db.SaveChangesAsync(Token);
            });
        }

        public async Task<int> AuditCountAsync(string action)
        {
            var count = 0;
            await host.WithDbAsync(async db => count = await db.AuditEntries.CountAsync(e => e.Action == action, Token));
            return count;
        }

        public ValueTask DisposeAsync() => host.DisposeAsync();
    }
}
