using System.Text.Json;
using System.Text.Json.Serialization;
using AzuraPortail.Api;
using AzuraPortail.Api.Accounts;
using AzuraPortail.Api.Billing;
using AzuraPortail.Api.Devices;
using AzuraPortail.Infrastructure;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = RequestBody.MaxBytes);
builder.Services.AddPortalInfrastructure();
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
    context.ProblemDetails.Extensions.TryAdd(
        ApiErrors.CodeKey,
        ApiErrors.DefaultCode(context.ProblemDetails.Status)));

builder.Services.AddOptions<ForwardedHeadersOptions>().Configure<IConfiguration>((options, configuration) =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    var portal = configuration.GetSection(PortalOptions.Section).Get<PortalOptions>();
    foreach (var network in portal?.TrustedProxies ?? [])
    {
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    }
});
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(
        new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
    options.SerializerOptions.RespectNullableAnnotations = true;
    options.SerializerOptions.RespectRequiredConstructorParameters = true;
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));
builder.Services.AddSingleton<LoginThrottle>();
builder.Services.AddKeyedSingleton<LoginThrottle>(StudioEndpoints.PairThrottle);
builder.Services.AddKeyedSingleton<LoginThrottle>(PlanningEndpoints.FeedThrottle);
builder.Services.AddKeyedSingleton<LoginThrottle>(SetupEndpoints.TestThrottle);
builder.Services.AddSingleton<IAuthorizationHandler, AccessRequirementHandler>();
builder.Services.AddSingleton<IAuthorizationHandler, DeviceRequirementHandler>();
builder.Services.AddAuthentication(SessionAuthentication.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, SessionAuthentication>(SessionAuthentication.SchemeName, null)
    .AddScheme<AuthenticationSchemeOptions, DeviceAuthentication>(DeviceAuthentication.SchemeName, null)
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthentication>(ApiKeyAuthentication.SchemeName, null);

// Une route qui n'a déclaré aucune règle est refusée à tout le monde.
builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder()
    .RequireAssertion(context => context.Resource is HttpContext http && http.GetEndpoint() is null)
    .Build());

var app = builder.Build();

// Migrations, premier admin et dernier recours : lancés à la demande, jamais au démarrage.
if (args is ["migrate"])
{
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<PortalDbContext>().Database.MigrateAsync();
    return 0;
}

if (args is [CreateAdminCommand.Name, .. var arguments])
{
    return await CreateAdminCommand.RunAsync(app.Services, arguments, Console.Out, Console.Error);
}

if (args is [ResetOtpCommand.Name, .. var target])
{
    return await ResetOtpCommand.RunAsync(app.Services, target, Console.Error);
}

if (args is [var command, ..] && MaintenanceCommands.Knows(command))
{
    return await MaintenanceCommands.RunAsync(app.Services, args, Console.Error);
}

// Réglage absent : refus de démarrer, plutôt qu'une erreur à la première invitation ou connexion.
app.Services.GetRequiredService<SecretProtector>().RequireOwnKey(app.Environment.IsDevelopment());
_ = app.Services.GetRequiredService<IOptions<PortalOptions>>().Value.Link("/");

// Sans reverse proxy déclaré, toutes les connexions semblent venir de la même adresse, et HSTS n'est pas posé.
if (!app.Environment.IsDevelopment()
    && app.Services.GetRequiredService<IOptions<PortalOptions>>().Value.TrustedProxies.Length == 0)
{
    app.Logger.LogWarning("Réglage 'Portal:TrustedProxies' vide : à renseigner derrière un reverse proxy.");
}

app.Services.WarnOnRefusedAzuraCastAddress(app.Logger);

app.UseForwardedHeaders();
app.UseHsts();
app.UseSecurityHeaders(app.Environment.WebRootFileProvider);
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseCsrfProtection();

app.MapHealth();
app.MapSession();
app.MapOtp();
app.MapAccounts();
app.MapShows();
app.MapAudio();
app.MapMontage();
app.MapAds();
app.MapSegments();
app.MapVoiceTracks();
app.MapSchedule();
app.MapRundowns();
app.MapRecordings();
app.MapPlanning();
app.MapDashboard();
app.MapOnAir();
app.MapArchive();
app.MapStation();
app.MapSetup();
app.MapAudit();
app.MapNotifications();
app.MapDevices();
app.MapStudio();
app.MapMusic();
app.MapPlaylists();
app.MapQuota();
app.MapStatistics();
app.MapShowReports();
app.MapClocks();
app.MapPreparedShows();
app.MapBilling();
app.MapApiKeys();
app.Map("/api/{**path}", () => Results.Problem(statusCode: StatusCodes.Status404NotFound)).AllowAnonymous();
app.MapFallbackToFile("index.html").AllowAnonymous();

await app.RunAsync();
return 0;
