using System.Data.Common;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Core;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Ads;
using AzuraPortail.Core.Archive;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Segments;
using AzuraPortail.Core.Theming;
using AzuraPortail.Infrastructure.Branding;
using Microsoft.Net.Http.Headers;

namespace AzuraPortail.Api;

public static partial class StationEndpoints
{
    public const string DefaultName = "AzuraPortail";

    public sealed record BrandingView(
        string Name,
        string? Slogan,
        string Language,
        string? TimeZone,
        string? LogoLight,
        string? LogoDark,
        string? Icon);

    public sealed record ThemeView(
        ThemeSettings Settings,
        IReadOnlyList<ThemeWarning> Warnings,
        IReadOnlyDictionary<string, string> Light,
        IReadOnlyDictionary<string, string> Dark);

    /// <summary>Thème lu dans un fichier, pas encore enregistré.</summary>
    public sealed record ImportView(ThemeView Theme, bool IgnoredColors);

    public sealed record LoudnessView(double Lufs, double PeakDb);

    public sealed record SettingsView(
        StationIdentity Identity,
        ThemeView Theme,
        string? LogoLight,
        string? LogoDark,
        string? Icon,
        bool CustomIcon,
        LoudnessView Loudness,
        int EmptySlotAlertMinutes,
        int AdMinAiredPercent,
        int ArchiveRetentionDays);

    public sealed record ArchiveSettingsRequest(int RetentionDays);

    public sealed record AdSettingsRequest(int MinAiredPercent);

    public sealed record SegmentSettingsRequest(int EmptySlotAlertMinutes);

    public static void MapStation(this IEndpointRouteBuilder routes)
    {
        MapBranding(routes);
        MapSettings(routes.MapGroup("/api/settings"));
    }

    /// <summary>Ouvert : la page de connexion et la feuille de style précèdent toute session.</summary>
    private static void MapBranding(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/branding", async (StationSettingsService service, CancellationToken cancellationToken) =>
        {
            var station = await service.FindAsync(cancellationToken);
            var assets = await service.AssetsAsync(cancellationToken);
            return new BrandingView(
                station?.Name ?? DefaultName,
                station?.Slogan,
                station?.Language ?? "fr",
                station?.TimeZone,
                Url(assets, AssetKind.LogoLight),
                Url(assets, AssetKind.LogoDark),
                Url(assets, AssetKind.Icon) ?? Url(assets, AssetKind.IconAuto));
        }).AllowAnonymous();

        routes.MapGet("/api/theme.css", async (
            HttpContext context,
            StationSettingsService service,
            ILoggerFactory loggers,
            CancellationToken cancellationToken) =>
        {
            Station? station = null;
            try
            {
                station = await service.FindAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is DbException or InvalidOperationException { InnerException: DbException })
            {
                // Base indisponible : le site reste lisible aux couleurs d'origine.
                LogThemeUnavailable(loggers.CreateLogger(typeof(StationEndpoints)), exception);
            }

            var css = ThemePalette.From(StationSettingsService.ThemeOf(station)).ToCss();
            var bytes = System.Text.Encoding.UTF8.GetBytes(css);
            var tag = new EntityTagHeaderValue(
                $"\"{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))}\"");
            context.Response.Headers.CacheControl = "no-cache";
            return Results.Bytes(bytes, "text/css; charset=utf-8", entityTag: tag);
        }).AllowAnonymous();

        // Seul le nom de fichier exact est servi : « {kind} » est l'un des trois de la liste.
        routes.MapGet("/api/branding/{kind}", async (
            string kind,
            HttpContext context,
            StationSettingsService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryKind(kind, out var assetKind))
            {
                return NotFound();
            }

            var asset = await service.AssetAsync(assetKind, cancellationToken)
                ?? (assetKind == AssetKind.Icon
                    ? await service.AssetAsync(AssetKind.IconAuto, cancellationToken)
                    : null);
            if (asset is null)
            {
                return NotFound();
            }

            context.Response.Headers.CacheControl = "no-cache";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.Bytes(asset.Data, asset.ContentType, entityTag: new($"\"{asset.Hash}\""));
        }).AllowAnonymous();
    }

    private static void MapSettings(RouteGroupBuilder settings)
    {
        settings.MapGet("/station", async (StationSettingsService service, CancellationToken cancellationToken) =>
        {
            if (await service.FindAsync(cancellationToken) is not { } station)
            {
                return NotFound();
            }

            var assets = await service.AssetsAsync(cancellationToken);
            return Results.Ok(new SettingsView(
                new(station.Name, station.Slogan, station.TimeZone, station.Language),
                View(StationSettingsService.ThemeOf(station)),
                Url(assets, AssetKind.LogoLight),
                Url(assets, AssetKind.LogoDark),
                Url(assets, AssetKind.Icon) ?? Url(assets, AssetKind.IconAuto),
                assets.Any(a => a.Kind == AssetKind.Icon),
                new(station.TargetLufs, station.TargetPeakDb),
                station.EmptySlotAlertMinutes,
                station.AdMinAiredPercent,
                station.ArchiveRetentionDays));
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Read);

        settings.MapPut("/station", async (
            StationIdentity identity, StationSettingsService service, CancellationToken cancellationToken) =>
            await service.SetIdentityAsync(identity, cancellationToken) switch
            {
                null => Results.NoContent(),
                IdentityError.UnknownTimeZone => Invalid(ApiErrors.InvalidTimeZone),
                _ => Invalid(ApiErrors.InvalidRequest),
            }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        settings.MapPut("/loudness", async (
            LoudnessView request, StationSettingsService service, CancellationToken cancellationToken) =>
        {
            var target = new LoudnessTarget(request.Lufs, request.PeakDb);
            if (!target.IsValid)
            {
                return Invalid(ApiErrors.InvalidRequest);
            }

            await service.SetLoudnessAsync(target, cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        settings.MapPut("/segments", async (
            SegmentSettingsRequest request, StationSettingsService service, CancellationToken cancellationToken) =>
        {
            if (request.EmptySlotAlertMinutes is < SegmentRules.MinAlertMinutes or > SegmentRules.MaxAlertMinutes)
            {
                return Invalid(ApiErrors.InvalidRequest);
            }

            await service.SetEmptySlotAlertAsync(request.EmptySlotAlertMinutes, cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        settings.MapPut("/ads", async (
            AdSettingsRequest request, StationSettingsService service, CancellationToken cancellationToken) =>
        {
            if (request.MinAiredPercent is < AdAiring.LowestMinPercent or > 100)
            {
                return Invalid(ApiErrors.InvalidRequest);
            }

            await service.SetAdMinAiredPercentAsync(request.MinAiredPercent, cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        settings.MapPut("/archive", async (
            ArchiveSettingsRequest request, StationSettingsService service, CancellationToken cancellationToken) =>
        {
            if (request.RetentionDays is < ArchiveRules.MinRetentionDays or > ArchiveRules.MaxRetentionDays)
            {
                return Invalid(ApiErrors.InvalidRequest);
            }

            await service.SetArchiveRetentionAsync(request.RetentionDays, cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        settings.MapPost("/theme/preview", (ThemeSettings theme) =>
            theme.IsValid ? Results.Ok(View(theme)) : Invalid(ApiErrors.InvalidRequest))
            .RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        settings.MapPut("/theme", async (
            ThemeSettings theme, StationSettingsService service, CancellationToken cancellationToken) =>
        {
            if (!theme.IsValid)
            {
                return Invalid(ApiErrors.InvalidRequest);
            }

            await service.SetThemeAsync(theme, cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        settings.MapDelete("/theme", async (StationSettingsService service, CancellationToken cancellationToken) =>
        {
            await service.SetThemeAsync(null, cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        settings.MapGet("/theme/export", async (StationSettingsService service, CancellationToken cancellationToken) =>
            await service.FindAsync(cancellationToken) is { } station
                ? Results.File(
                    ThemeFile.Write(station.Name, StationSettingsService.ThemeOf(station)),
                    "application/json",
                    "theme.json")
                : NotFound())
            .RequireAccess(PortalAction.ManageSettings, AccessLevel.Read);

        // Rien n'est enregistré : le thème lu passe d'abord par l'aperçu.
        settings.MapPost("/theme/import", async (
            HttpRequest request, StationSettingsService service, CancellationToken cancellationToken) =>
        {
            if (await RequestBody.ReadAsync(request, ThemeFile.MaxBytes, cancellationToken) is not { } file
                || ThemeFile.Read(file, StationSettingsService.ThemeOf(await service.FindAsync(cancellationToken)))
                    is not { } theme)
            {
                return Invalid(ApiErrors.InvalidTheme);
            }

            return Results.Ok(new ImportView(View(theme.Settings), theme.IgnoredColors));
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        // Le fichier est le corps de la requête. Son type est établi par le décodage, pas par l'en-tête.
        settings.MapPut("/images/{kind}", async (
            string kind,
            HttpRequest request,
            StationSettingsService service,
            CancellationToken cancellationToken) =>
        {
            if (!TryKind(kind, out var assetKind))
            {
                return NotFound();
            }

            if (await RequestBody.ReadAsync(request, LogoImage.MaxBytes, cancellationToken) is not { } file)
            {
                return Invalid(ApiErrors.ImageTooLarge);
            }

            return await service.SetImageAsync(assetKind, file, cancellationToken) switch
            {
                null => Results.NoContent(),
                ImageError.TooLarge => Invalid(ApiErrors.ImageTooLarge),
                _ => Invalid(ApiErrors.InvalidImage),
            };
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);

        settings.MapDelete("/images/{kind}", async (
            string kind, StationSettingsService service, CancellationToken cancellationToken) =>
        {
            if (!TryKind(kind, out var assetKind))
            {
                return NotFound();
            }

            await service.RemoveImageAsync(assetKind, cancellationToken);
            return Results.NoContent();
        }).RequireAccess(PortalAction.ManageSettings, AccessLevel.Write);
    }

    private static ThemeView View(ThemeSettings theme)
    {
        var palette = ThemePalette.From(theme);
        return new(theme, palette.Warnings, Merge(palette.Light, palette.Shape), Merge(palette.Dark, palette.Shape));

        static Dictionary<string, string> Merge(
            IReadOnlyDictionary<string, string> colors, IReadOnlyDictionary<string, string> shape) =>
            colors.Concat(shape).ToDictionary();
    }

    private static bool TryKind(string kind, out AssetKind assetKind)
    {
        AssetKind? found = kind switch
        {
            "logo-light" => AssetKind.LogoLight,
            "logo-dark" => AssetKind.LogoDark,
            "icon" => AssetKind.Icon,
            _ => null,
        };
        assetKind = found ?? default;
        return found is not null;
    }

    private static string? Url(IReadOnlyList<AssetInfo> assets, AssetKind kind)
    {
        var asset = assets.FirstOrDefault(a => a.Kind == kind);
        if (asset is null)
        {
            return null;
        }

        var name = kind switch { AssetKind.LogoLight => "logo-light", AssetKind.LogoDark => "logo-dark", _ => "icon" };
        return $"/api/branding/{name}?v={asset.Hash[..12]}";
    }

    private static IResult Invalid(string code) => ApiErrors.Problem(StatusCodes.Status400BadRequest, code);

    private static IResult NotFound() => ApiErrors.Problem(StatusCodes.Status404NotFound, ApiErrors.NotFound);

    [LoggerMessage(LogLevel.Warning, "Thème illisible en base : couleurs d'origine servies.")]
    private static partial void LogThemeUnavailable(ILogger logger, Exception exception);
}
