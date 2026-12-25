using System.Diagnostics;
using System.Text;
using Microsoft.AspNetCore.Http.Features;

namespace AzuraCastSimulator;

/// <summary>
/// Flux public comme Icecast (constaté sur la 0.24.3) : quelques secondes d'avance à la connexion, puis le temps
/// réel, et un titre glissé tous les 16 000 octets. Le son est un silence valide.
/// </summary>
public static class StreamApi
{
    public const string Path = "/listen/radio.mp3";

    private const int TitleInterval = 16_000;

    private const double FrameSeconds = 1152 / 44100d;

    private const double HeadStartSeconds = 4;

    public static void MapStreamApi(this IEndpointRouteBuilder routes) =>
        routes.MapGet(Path, async (HttpContext context, SimStation station, SimFailure failure) =>
        {
            if (failure.Stream == StreamState.Down)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            context.Response.ContentType = "audio/mpeg";
            var withTitles = context.Request.Headers["Icy-MetaData"] == "1";
            if (withTitles)
            {
                context.Response.Headers["icy-metaint"] = "16000";
            }

            // MPEG 1 couche III, 128 kbit/s, 44,1 kHz ; tout à zéro ensuite : aucun son.
            var frame = new byte[417];
            (frame[0], frame[1], frame[2]) = (0xFF, 0xFB, 0x90);
            var clock = Stopwatch.StartNew();
            var untilTitle = TitleInterval;
            var title = string.Empty;
            for (var sent = 0L; failure.Stream != StreamState.Down; sent++)
            {
                var ahead = (sent * FrameSeconds) - HeadStartSeconds - clock.Elapsed.TotalSeconds;
                if (ahead > 0.1)
                {
                    await context.Response.Body.FlushAsync(context.RequestAborted);
                    await Task.Delay(TimeSpan.FromSeconds(ahead), context.RequestAborted);
                }

                var rest = frame.AsMemory();
                while (withTitles && rest.Length >= untilTitle)
                {
                    await context.Response.Body.WriteAsync(rest[..untilTitle], context.RequestAborted);
                    rest = rest[untilTitle..];
                    untilTitle = TitleInterval;
                    var next = failure.Stream == StreamState.Fallback
                        ? "StreamTitle='';"
                        : $"StreamTitle='{station.Read(s => s.Current?.Media.Title) ?? "Essai"}';";
                    await context.Response.Body.WriteAsync(
                        next == title ? new byte[1] : Block(next), context.RequestAborted);
                    title = next;
                }

                await context.Response.Body.WriteAsync(rest, context.RequestAborted);
                untilTitle -= rest.Length;
            }

            context.Abort();
        });

    private static byte[] Block(string title)
    {
        var text = Encoding.UTF8.GetBytes(title);
        var blocks = (text.Length + 15) / 16;
        var block = new byte[1 + (blocks * 16)];
        block[0] = (byte)blocks;
        text.CopyTo(block, 1);
        return block;
    }
}
