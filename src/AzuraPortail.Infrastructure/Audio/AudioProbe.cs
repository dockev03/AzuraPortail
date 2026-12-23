using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AzuraPortail.Core.Audio;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.Audio;

/// <summary>Résultat de l'analyse : un motif de refus, ou le format, la durée et la forme d'onde.</summary>
public sealed record AudioAnalysis(string? Rejection, string? Format = null, int DurationMs = 0, byte[]? Peaks = null)
{
    public static AudioAnalysis Refused(string rejection) => new(rejection);
}

/// <summary>
/// FFmpeg face à un fichier hostile : formats d'une liste fermée, aucun protocole réseau, durée et mémoire
/// bridées, arguments en liste, jamais par un shell.
/// </summary>
public sealed class AudioProbe(IOptions<AudioOptions> options)
{
    private const string Formats = "mp3,wav,flac,aac,ogg";

    private const int SampleRate = 8000;

    /// <summary>Une crête toutes les 50 ms avant réduction.</summary>
    private const int WindowSamples = SampleRate / 20;

    /// <summary>En dessous, ffprobe devine le format plus qu'il ne le reconnaît.</summary>
    private const int MinProbeScore = 25;

    private const int MaxOutput = 256 * 1024;

    private static readonly TimeSpan _timeout = TimeSpan.FromMinutes(10);

    /// <summary>Communs aux deux outils : ils précèdent le fichier.</summary>
    private static readonly string[] _guards =
        ["-v", "error", "-max_alloc", "268435456", "-protocol_whitelist", "file,pipe", "-format_whitelist", Formats];

    public async Task<AudioAnalysis> AnalyzeAsync(string source, string preview, CancellationToken cancellationToken)
    {
        if (await ProbeAsync(source, cancellationToken) is not { } format)
        {
            return AudioAnalysis.Refused(AudioRejection.NotAudio);
        }

        var (samples, windows, decoded) = await DecodeAsync(source, cancellationToken);
        var duration = TimeSpan.FromSeconds((double)samples / SampleRate);
        if (duration > AudioRules.MaxDuration)
        {
            return AudioAnalysis.Refused(AudioRejection.TooLong);
        }

        if (!decoded || duration < TimeSpan.FromMilliseconds(100))
        {
            return AudioAnalysis.Refused(AudioRejection.NotAudio);
        }

        // Écrit à côté puis renommé : une pré-écoute n'est jamais servie à moitié.
        var partial = preview + ".part";
        var (code, _) = await RunAsync(
            options.Value.FFmpeg,
            ["-nostdin", "-y", .. _guards, "-i", source, "-map", "0:a:0", "-vn", "-map_metadata", "-1",
                "-threads", "1", "-ac", "2", "-ar", "44100", "-b:a", "128k", "-f", "mp3", partial],
            cancellationToken);
        if (code != 0)
        {
            File.Delete(partial);
            return AudioAnalysis.Refused(AudioRejection.NotAudio);
        }

        File.Move(partial, preview, overwrite: true);
        return new(null, format, (int)duration.TotalMilliseconds, AudioRules.Downsample(windows));
    }

    private async Task<string?> ProbeAsync(string source, CancellationToken cancellationToken)
    {
        var (code, output) = await RunAsync(
            options.Value.FFprobe,
            [.. _guards, "-show_entries", "format=format_name,probe_score:stream=codec_type,codec_name",
                "-of", "json", source],
            cancellationToken);
        if (code != 0)
        {
            return null;
        }

        using var json = JsonDocument.Parse(output);
        if (!json.RootElement.TryGetProperty("format", out var format)
            || !json.RootElement.TryGetProperty("streams", out var streams)
            || format.GetProperty("probe_score").GetInt32() < MinProbeScore)
        {
            return null;
        }

        var name = format.GetProperty("format_name").GetString()!;
        var codec = streams.EnumerateArray()
            .Where(s => s.GetProperty("codec_type").GetString() == "audio")
            .Select(s => s.GetProperty("codec_name").GetString())
            .FirstOrDefault();
        var allowed = codec is "mp3" or "flac" or "aac" or "vorbis" or "opus"
            || codec?.StartsWith("pcm_", StringComparison.Ordinal) == true;
        return allowed && Formats.Split(',').Contains(name) ? name : null;
    }

    /// <summary>Décode tout le son en mono 8 kHz : la durée réelle et les crêtes, sans croire l'en-tête.</summary>
    private async Task<(long Samples, List<short> Windows, bool Success)> DecodeAsync(
        string source, CancellationToken cancellationToken)
    {
        var limit = ((int)AudioRules.MaxDuration.TotalSeconds + 1).ToString(CultureInfo.InvariantCulture);
        var windows = new List<short>();
        long samples = 0;
        var (code, _) = await RunAsync(
            options.Value.FFmpeg,
            ["-nostdin", .. _guards, "-i", source, "-map", "0:a:0", "-threads", "1", "-t", limit,
                "-ac", "1", "-ar", SampleRate.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "pipe:1"],
            cancellationToken,
            async (stream, token) =>
            {
                var buffer = new byte[64 * 1024];
                var pending = 0;
                var peak = 0;
                int read;
                while ((read = await stream.ReadAsync(buffer.AsMemory(pending), token)) > 0)
                {
                    var available = pending + read;
                    var offset = 0;
                    for (; offset + 1 < available; offset += 2)
                    {
                        var value = BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(offset));
                        peak = Math.Max(peak, Math.Min(Math.Abs((int)value), short.MaxValue));
                        if (++samples % WindowSamples == 0)
                        {
                            windows.Add((short)peak);
                            peak = 0;
                        }
                    }

                    pending = available - offset;
                    if (pending > 0)
                    {
                        buffer[0] = buffer[offset];
                    }
                }

                if (samples % WindowSamples != 0)
                {
                    windows.Add((short)peak);
                }
            });
        return (samples, windows, code == 0);
    }

    private static async Task<(int Code, string Output)> RunAsync(
        string tool,
        IEnumerable<string> arguments,
        CancellationToken cancellationToken,
        Func<Stream, CancellationToken, Task>? read = null)
    {
        var start = new ProcessStartInfo(tool)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception exception)
        {
            // Outil absent : une panne du serveur, pas un refus du fichier.
            throw new InvalidOperationException($"Outil audio '{tool}' introuvable.", exception);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            // Les messages sont lus pour ne pas bloquer le processus, et jamais journalisés.
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
            var output = string.Empty;
            if (read is null)
            {
                var buffer = new char[MaxOutput];
                var length = await process.StandardOutput.ReadBlockAsync(buffer, timeout.Token);
                output = new string(buffer, 0, length);
                await process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
            }
            else
            {
                await read(process.StandardOutput.BaseStream, timeout.Token);
            }

            await errors;
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, output);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (-1, string.Empty);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }
}
