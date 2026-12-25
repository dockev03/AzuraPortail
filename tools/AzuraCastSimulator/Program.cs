using AzuraCastSimulator;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<SimClock>();
builder.Services.AddSingleton<SimStation>();
builder.Services.AddSingleton<SimUploads>();
builder.Services.AddSingleton<SimFailure>();

var app = builder.Build();

var apiKey = app.Configuration["Simulator:ApiKey"]
    ?? throw new InvalidOperationException("Simulator:ApiKey absente.");
var stationId = app.Configuration.GetValue("Simulator:StationId", 1);
app.Services.GetRequiredService<SimClock>().Speed = app.Configuration.GetValue("Simulator:Speed", 1d);

app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (path.StartsWithSegments("/api"))
    {
        var failure = context.RequestServices.GetRequiredService<SimFailure>();
        if (failure.Delay > TimeSpan.Zero)
        {
            await Task.Delay(failure.Delay, context.RequestAborted);
        }

        if (failure.Status is { } status)
        {
            context.Response.StatusCode = status;
            return;
        }

        if (!path.StartsWithSegments("/api/nowplaying") && context.Request.Headers["X-API-Key"] != apiKey)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(NativeApi.Error(403, "Access denied."));
            return;
        }
    }

    try
    {
        await next(context);
    }
    catch (SimException exception)
    {
        context.Response.StatusCode = exception.Status;
        await context.Response.WriteAsJsonAsync(
            new { code = exception.Code, message = exception.Message, media = exception.Media });
    }
});

app.MapNativeApi(stationId);
app.MapPluginApi(stationId);
app.MapStreamApi();
app.MapControlApi();

await app.RunAsync();
