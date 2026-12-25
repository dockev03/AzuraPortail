using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using AzuraPortail.Core;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Theming;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Branding;

public sealed record StationIdentity(string Name, string? Slogan, string TimeZone, string Language);

public enum IdentityError
{
    Invalid,
    UnknownTimeZone,
}

public sealed record AssetInfo(AssetKind Kind, string Hash);

public sealed class StationSettingsService(PortalDbContext db, AuditLog audit, TimeProvider timeProvider)
{
    private static readonly JsonSerializerOptions _themeJson = new(JsonSerializerOptions.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static ThemeSettings ThemeOf(Station? station) =>
        station?.Theme is { } json
        && JsonSerializer.Deserialize<ThemeSettings>(json, _themeJson) is { IsValid: true } theme
            ? theme
            : ThemeSettings.Default;

    /// <summary>Nul avant la création de la station.</summary>
    public Task<Station?> FindAsync(CancellationToken cancellationToken) =>
        db.Stations.AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    /// <summary>Sans les octets des images.</summary>
    public async Task<IReadOnlyList<AssetInfo>> AssetsAsync(CancellationToken cancellationToken) =>
        await db.StationAssets.Select(a => new AssetInfo(a.Kind, a.Hash)).ToListAsync(cancellationToken);

    public Task<StationAsset?> AssetAsync(AssetKind kind, CancellationToken cancellationToken) =>
        db.StationAssets.AsNoTracking().SingleOrDefaultAsync(a => a.Kind == kind, cancellationToken);

    public async Task<IdentityError?> SetIdentityAsync(StationIdentity identity, CancellationToken cancellationToken)
    {
        var name = identity.Name.Trim();
        var slogan = string.IsNullOrWhiteSpace(identity.Slogan) ? null : identity.Slogan.Trim();

        // V1 : le français seulement. Le nom sert aussi d'objet d'e-mail : une seule ligne.
        if (name.Length is 0 or > 200 || slogan?.Length > 300 || identity.Language != "fr"
            || name.Any(char.IsControl) || slogan?.Any(char.IsControl) == true)
        {
            return IdentityError.Invalid;
        }

        if (identity.TimeZone.Length > 64 || StationClock.TryCreate(identity.TimeZone, timeProvider) is null)
        {
            return IdentityError.UnknownTimeZone;
        }

        var station = await db.Stations.SingleAsync(cancellationToken);
        var before = Snapshot(station);
        station.Name = name;
        station.Slogan = slogan;
        station.TimeZone = identity.TimeZone;
        station.Language = identity.Language;
        var after = Snapshot(station);
        if (before != after)
        {
            audit.Add(station.Id, AuditActions.StationUpdated, "station", station.Id, station.Name, before, after);
        }

        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>Vaut pour les prochains sons : ceux déjà corrigés ne changent pas.</summary>
    public async Task SetLoudnessAsync(LoudnessTarget target, CancellationToken cancellationToken)
    {
        var station = await db.Stations.SingleAsync(cancellationToken);
        var before = station.Loudness;
        if (before == target)
        {
            return;
        }

        station.TargetLufs = target.Lufs;
        station.TargetPeakDb = target.PeakDb;
        audit.Add(
            station.Id, AuditActions.StationLoudnessChanged, "station", station.Id, station.Name,
            new { before.Lufs, before.PeakDb }, new { target.Lufs, target.PeakDb });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Ne rejuge pas les passages déjà comptés.</summary>
    public async Task SetAdMinAiredPercentAsync(int percent, CancellationToken cancellationToken)
    {
        var station = await db.Stations.SingleAsync(cancellationToken);
        var before = station.AdMinAiredPercent;
        if (before == percent)
        {
            return;
        }

        station.AdMinAiredPercent = percent;
        audit.Add(
            station.Id, AuditActions.StationAdThresholdChanged, "station", station.Id, station.Name,
            new { Percent = before }, new { Percent = percent });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>La purge de la nuit suivante applique la nouvelle durée.</summary>
    public async Task SetArchiveRetentionAsync(int days, CancellationToken cancellationToken)
    {
        var station = await db.Stations.SingleAsync(cancellationToken);
        var before = station.ArchiveRetentionDays;
        if (before == days)
        {
            return;
        }

        station.ArchiveRetentionDays = days;
        audit.Add(
            station.Id, AuditActions.StationArchiveChanged, "station", station.Id, station.Name,
            new { Days = before }, new { Days = days });
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetEmptySlotAlertAsync(int minutes, CancellationToken cancellationToken)
    {
        var station = await db.Stations.SingleAsync(cancellationToken);
        var before = station.EmptySlotAlertMinutes;
        if (before == minutes)
        {
            return;
        }

        station.EmptySlotAlertMinutes = minutes;
        audit.Add(
            station.Id, AuditActions.StationSlotAlertChanged, "station", station.Id, station.Name,
            new { Minutes = before }, new { Minutes = minutes });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary><paramref name="theme"/> nul : retour aux valeurs d'origine.</summary>
    public async Task SetThemeAsync(ThemeSettings? theme, CancellationToken cancellationToken)
    {
        var station = await db.Stations.SingleAsync(cancellationToken);
        var before = ThemeOf(station);
        var next = theme is null
            ? ThemeSettings.Default
            : theme with
            {
                Primary = theme.Primary.ToUpperInvariant(),
                Secondary = theme.Secondary.ToUpperInvariant(),
            };
        station.Theme = theme is null ? null : JsonSerializer.Serialize(next, _themeJson);
        if (before != next)
        {
            audit.Add(
                station.Id, AuditActions.StationThemeChanged, "station", station.Id, station.Name, before, next);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<ImageError?> SetImageAsync(AssetKind kind, byte[] file, CancellationToken cancellationToken)
    {
        var (image, error) = LogoImage.Reencode(file);
        if (image is null)
        {
            return error;
        }

        var station = await db.Stations.SingleAsync(cancellationToken);
        await StoreAsync(station.Id, kind, image, cancellationToken);
        if (kind == AssetKind.LogoLight)
        {
            await StoreAsync(station.Id, AssetKind.IconAuto, LogoImage.Icon(image.Data), cancellationToken);
        }

        audit.Add(station.Id, AuditActions.StationLogoChanged, "station", station.Id, station.Name,
            after: new { kind = KindName(kind) });
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    public async Task RemoveImageAsync(AssetKind kind, CancellationToken cancellationToken)
    {
        var station = await db.Stations.SingleAsync(cancellationToken);
        var assets = await db.StationAssets
            .Where(a => a.Kind == kind || (kind == AssetKind.LogoLight && a.Kind == AssetKind.IconAuto))
            .ToListAsync(cancellationToken);
        if (assets.Count == 0)
        {
            return;
        }

        db.StationAssets.RemoveRange(assets);
        audit.Add(station.Id, AuditActions.StationLogoRemoved, "station", station.Id, station.Name,
            before: new { kind = KindName(kind) });
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task StoreAsync(Guid stationId, AssetKind kind, EncodedImage image, CancellationToken cancellationToken)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(image.Data));
        var asset = await db.StationAssets.SingleOrDefaultAsync(a => a.Kind == kind, cancellationToken);
        if (asset is null)
        {
            db.StationAssets.Add(new StationAsset
            {
                StationId = stationId,
                Kind = kind,
                ContentType = image.ContentType,
                Data = image.Data,
                Hash = hash,
            });
        }
        else
        {
            asset.ContentType = image.ContentType;
            asset.Data = image.Data;
            asset.Hash = hash;
        }
    }

    private static string KindName(AssetKind kind) => JsonNamingPolicy.SnakeCaseLower.ConvertName(kind.ToString());

    private static StationIdentity Snapshot(Station station) =>
        new(station.Name, station.Slogan, station.TimeZone, station.Language);
}
