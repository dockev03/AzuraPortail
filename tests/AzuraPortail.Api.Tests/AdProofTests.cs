using System.Net;
using System.Text;
using System.Text.Json;
using AzuraPortail.Api.Tests.Accounts;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Plays;
using AzuraPortail.Infrastructure.Archive;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AzuraPortail.Api.Tests;

/// <summary>Justificatif et extraits (PUB-09). Mercredi 10 juin 2026 : 7h à Paris = 5h UTC.</summary>
public sealed partial class AdProofTests
{
    private const int FrameLength = 417;

    private const double FrameSeconds = 1152 / 44100d;

    private static readonly DateTimeOffset _seven = new(2026, 6, 10, 5, 0, 0, TimeSpan.Zero);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_proof_lists_only_what_was_proved_with_listeners_minus_the_recorder()
    {
        await using var host = await PortalHost.StartAsync();
        var (manager, _, campaign) = await SeedAsync(host);
        await AirAsync(host, campaign, 0);
        await SampleAsync(host, 10, 12, isLive: false);
        await AirAsync(host, campaign, 600, studio: true);
        await SampleAsync(host, 610, 8);
        await AirAsync(host, campaign, 1200, status: AdPlacementStatus.Missed);
        await AirAsync(host, campaign, 1800, status: AdPlacementStatus.Planned);

        var proof = await manager.JsonAsync($"/api/campaigns/{campaign.Id}/proof");

        var airings = proof.GetProperty("airings").EnumerateArray().ToList();
        Assert.Equal(2, airings.Count);
        Assert.Equal("2026-06-10T07:00:00+02:00", airings[0].GetProperty("at").GetString());
        Assert.False(airings[0].GetProperty("isLive").GetBoolean());
        Assert.Equal(11, airings[0].GetProperty("listeners").GetInt32());
        Assert.True(airings[1].GetProperty("isLive").GetBoolean());
        Assert.Equal(7, airings[1].GetProperty("listeners").GetInt32());
        Assert.False(proof.GetProperty("isFinal").GetBoolean());

        var csv = await manager.GetAsync($"/api/campaigns/{campaign.Id}/proof/csv");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var lines = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync(Token))
            .Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Contains("Auditeurs connectés au moment du passage", lines[0], StringComparison.Ordinal);
        Assert.Equal("\"2026-06-10\";\"07:00:00\";\"UTC+02:00\";\"Pain chaud\";\"H24\";\"11\"", lines[1]);
        Assert.EndsWith("\"Direct\";\"7\"", lines[2], StringComparison.Ordinal);

        var pdf = await manager.GetAsync($"/api/campaigns/{campaign.Id}/proof/pdf");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        var text = Encoding.Latin1.GetString(await pdf.Content.ReadAsByteArrayAsync(Token));
        Assert.Contains("(Annonceur : Fournil)", text, StringComparison.Ordinal);
        Assert.Contains("10 / 2 / 1 / 0", text, StringComparison.Ordinal);
        Assert.Contains("Document provisoire", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_history_figure_of_azuracast_never_reaches_the_proof()
    {
        await using var host = await PortalHost.StartAsync();
        var (manager, _, campaign) = await SeedAsync(host);
        // L'historique ne compte que les connexions terminées pendant le titre : souvent 0.
        await AirAsync(host, campaign, 0, listeners: 0);
        await SampleAsync(host, 10, 4, isLive: false);
        await AirAsync(host, campaign, 600, listeners: 9);

        var airings = (await manager.JsonAsync($"/api/campaigns/{campaign.Id}/proof")).GetProperty("airings");

        Assert.Equal(3, airings[0].GetProperty("listeners").GetInt32());
        Assert.Equal(JsonValueKind.Null, airings[1].GetProperty("listeners").ValueKind);
    }

    [Fact]
    public async Task Only_the_sales_person_who_created_the_campaign_hears_its_extracts()
    {
        await using var host = await PortalHost.StartAsync();
        var (manager, creator, campaign) = await SeedAsync(host);
        await WriteAsync(host, -60, 600);
        var airing = await AirAsync(host, campaign, 0, listeners: 5);
        await host.AddUserAsync("autre@example.test", otp: false, new Grant(Role.Sales, null));
        var colleague = await host.SignInAsync("autre@example.test");
        var url = $"/api/campaigns/{campaign.Id}/proof/airings/{airing}/audio";

        var extract = await creator.GetAsync(url + "?download=true");

        Assert.Equal(HttpStatusCode.OK, extract.StatusCode);
        Assert.Equal(
            "passage-2026-06-10_07h00m00+0200.mp3", extract.Content.Headers.ContentDisposition!.FileNameStar);
        // Le spot de 30 s, et 10 s de chaque côté.
        Assert.Equal(50, (await extract.Content.ReadAsByteArrayAsync(Token)).Length / FrameLength * FrameSeconds, 0.3);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await colleague.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client().GetAsync(url)).StatusCode);
        // Le reste de l'archive reste fermé au commercial.
        Assert.Equal(HttpStatusCode.Forbidden, (await creator.GetAsync(
            "/api/archive/audio?from=2026-06-10T05:00:00Z&to=2026-06-10T05:01:00Z")).StatusCode);

        var other = await colleague.JsonAsync($"/api/campaigns/{campaign.Id}/proof");
        Assert.False(other.GetProperty("canExtract").GetBoolean());
        Assert.False(other.GetProperty("airings")[0].GetProperty("hasExtract").GetBoolean());
        await host.WithDbAsync(async db => Assert.Equal(
            1, await db.AuditEntries.CountAsync(e => e.Action == AuditActions.ArchiveExtracted, Token)));
    }

    [Fact]
    public async Task Without_sound_in_the_archive_there_is_no_extract()
    {
        await using var host = await PortalHost.StartAsync();
        var (manager, _, campaign) = await SeedAsync(host);
        var airing = await AirAsync(host, campaign, 0, listeners: 5);

        var proof = await manager.JsonAsync($"/api/campaigns/{campaign.Id}/proof");
        var sound = await manager.GetAsync($"/api/campaigns/{campaign.Id}/proof/airings/{airing}/audio");

        Assert.False(proof.GetProperty("airings")[0].GetProperty("hasExtract").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, sound.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await manager.GetAsync(
            $"/api/campaigns/{campaign.Id}/proof/airings/{Guid.CreateVersion7()}/audio")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await manager.GetAsync($"/api/campaigns/{Guid.CreateVersion7()}/proof/pdf")).StatusCode);
    }

    [Fact]
    public async Task The_recorder_noted_in_the_sample_keeps_the_figure_after_the_purge()
    {
        await using var host = await PortalHost.StartAsync();
        var (manager, _, campaign) = await SeedAsync(host);
        await AirAsync(host, campaign, 0, listeners: 12);
        await SampleAsync(host, 10, 12, isLive: false, isRecorderListening: false);

        var proof = await manager.JsonAsync($"/api/campaigns/{campaign.Id}/proof");

        // Aucun trou en base, comme après la purge : sans le relevé, un auditeur serait retiré à tort.
        Assert.Equal(12, proof.GetProperty("airings")[0].GetProperty("listeners").GetInt32());
    }

    [Fact]
    public async Task A_live_airing_the_stream_did_not_carry_has_no_extract()
    {
        await using var host = await PortalHost.StartAsync();
        var (manager, _, campaign) = await SeedAsync(host);
        await WriteAsync(host, -60, 1200);
        var cut = await AirAsync(host, campaign, 0, studio: true);
        await SampleAsync(host, 10, 8, isLive: false);
        await AirAsync(host, campaign, 600, studio: true);
        await SampleAsync(host, 610, 8);

        var airings = (await manager.JsonAsync($"/api/campaigns/{campaign.Id}/proof")).GetProperty("airings");
        var sound = await manager.GetAsync($"/api/campaigns/{campaign.Id}/proof/airings/{cut}/audio");

        Assert.False(airings[0].GetProperty("hasExtract").GetBoolean());
        Assert.True(airings[1].GetProperty("hasExtract").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, sound.StatusCode);
    }

    private sealed record Seeded(Guid Id, Guid Spot, Guid Version, Guid Asset);

    /// <summary>Un responsable, le commercial créateur, et une campagne d'un spot validé.</summary>
    private static async Task<(PortalClient Manager, PortalClient Creator, Seeded Campaign)> SeedAsync(
        PortalHost host)
    {
        await host.AddUserAsync("resp@example.test", otp: true, new Grant(Role.StationManager, null));
        var creator = await host.AddUserAsync("com@example.test", otp: false, new Grant(Role.Sales, null));
        Seeded? seeded = null;
        await host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var advertiser = new Advertiser { StationId = station, Name = "Fournil", Sector = AdSector.Other };
            var campaign = new Campaign
            {
                StationId = station,
                AdvertiserId = advertiser.Id,
                Name = "Été",
                StartDate = new(2026, 6, 1),
                EndDate = new(2026, 6, 30),
                PlannedAirings = 10,
                Priority = 3,
                Status = CampaignStatus.Approved,
                ApprovedAt = new(2026, 5, 20, 8, 0, 0, TimeSpan.Zero),
                CreatedById = creator,
                SubmittedById = creator,
            };
            var asset = new AudioAsset
            {
                StationId = station,
                OwnerId = creator,
                Kind = AudioKind.Spot,
                Title = "Pain chaud",
                Status = AudioStatus.Ready,
            };
            var version = new AudioVersion
            {
                AssetId = asset.Id,
                FileId = Guid.CreateVersion7(),
                Number = 1,
                Origin = AudioOrigin.Upload,
                OriginalName = "pain.mp3",
                SizeBytes = 1,
                DurationMs = 30_000,
            };
            var spot = new Spot
            {
                StationId = station,
                CampaignId = campaign.Id,
                AudioAssetId = asset.Id,
                SubmittedById = creator,
                Status = SpotStatus.Approved,
                ApprovedVersionId = version.Id,
            };
            db.AddRange(advertiser, campaign, asset, version, spot);
            await db.SaveChangesAsync(Token);
            seeded = new(campaign.Id, spot.Id, version.Id, asset.Id);
        });
        return (await host.SignInAsync("resp@example.test"), await host.SignInAsync("com@example.test"), seeded!);
    }

    /// <summary>Un écran avec le spot, et son passage au journal s'il est diffusé.</summary>
    private static async Task<Guid> AirAsync(
        PortalHost host,
        Seeded campaign,
        double at,
        int? listeners = null,
        bool studio = false,
        string status = AdPlacementStatus.Aired)
    {
        var id = Guid.Empty;
        await host.WithDbAsync(async db =>
        {
            var station = await db.Stations.Select(s => s.Id).SingleAsync(Token);
            var due = _seven.AddSeconds(at);
            var item = new PlayoutItem
            {
                StationId = station,
                Source = PlayoutSource.AdBreak,
                Label = "Écran",
                DueAt = due,
                WindowEnd = due.AddSeconds(300),
                Mode = PlayoutMode.Soft,
                Priority = 1,
                Status = PlayoutStatus.Aired,
            };
            item.Media.Add(new()
            {
                Position = 1,
                AudioVersionId = campaign.Version,
                MediaRef = "spot",
                Title = "Pain chaud",
                DurationMs = 30_000,
            });
            var screen = new AdBreak
            {
                StationId = station,
                TemplateId = await TemplateAsync(db, station, campaign.Asset),
                Date = new DateOnly(2026, 6, 1).AddDays((int)at / 600),
                Name = "Écran",
                DueAt = due,
                WindowEnd = item.WindowEnd,
                Mode = PlayoutMode.Soft,
                MaxSeconds = 120,
                OpeningJingleId = campaign.Asset,
                ClosingJingleId = campaign.Asset,
                PlayoutItemId = item.Id,
            };
            var placement = new AdPlacement
            {
                AdBreakId = screen.Id,
                Position = 0,
                CampaignId = campaign.Id,
                SpotId = campaign.Spot,
                DurationMs = 30_000,
                AudioVersionId = campaign.Version,
                Status = status,
            };
            screen.Placements.Add(placement);
            db.AddRange(item, screen);
            if (status == AdPlacementStatus.Aired)
            {
                db.Plays.Add(new()
                {
                    StationId = station,
                    EventId = $"{(studio ? "studio" : "h24")}:{at}",
                    Origin = studio ? PlayOrigin.Studio : PlayOrigin.H24,
                    StartedAt = due,
                    EndedAt = due.AddSeconds(30),
                    PlanItemId = item.Id,
                    MediaPosition = 1,
                    Listeners = listeners,
                });
            }

            await db.SaveChangesAsync(Token);
            id = placement.Id;
        });
        return id;
    }

    private static async Task<Guid> TemplateAsync(
        Infrastructure.Persistence.PortalDbContext db, Guid station, Guid jingle)
    {
        if (await db.AdBreakTemplates.Select(t => (Guid?)t.Id).FirstOrDefaultAsync(Token) is { } existing)
        {
            return existing;
        }

        var template = new AdBreakTemplate
        {
            StationId = station,
            Name = "Écran",
            Days = 0b111_1111,
            Time = new(7, 0),
            Mode = PlayoutMode.Soft,
            ToleranceMinutes = 5,
            MaxSeconds = 120,
            OpeningJingleId = jingle,
            ClosingJingleId = jingle,
        };
        db.Add(template);
        return template.Id;
    }

    private static Task SampleAsync(
        PortalHost host, double at, int listeners, bool isLive = true, bool? isRecorderListening = null) =>
        host.WithDbAsync(async db =>
        {
            db.ListenerSamples.Add(new()
            {
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                At = _seven.AddSeconds(at),
                Listeners = listeners,
                IsLive = isLive,
                IsRecorderListening = isRecorderListening,
            });
            await db.SaveChangesAsync(Token);
        });

    /// <summary>Un fichier de trames muettes, avec sa ligne.</summary>
    private static async Task WriteAsync(PortalHost host, double from, double to)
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
                StationId = await db.Stations.Select(s => s.Id).SingleAsync(Token),
                StartedAt = start,
                DurationMs = (long)(count * FrameSeconds * 1000),
                Sha256 = new string('0', 64),
            });
            await db.SaveChangesAsync(Token);
        });
    }
}
