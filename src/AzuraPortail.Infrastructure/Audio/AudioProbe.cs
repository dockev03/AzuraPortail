using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AzuraPortail.Core.Audio;
using Microsoft.Extensions.Options;
using static System.FormattableString;

namespace AzuraPortail.Infrastructure.Audio;

/// <summary>Résultat de l'analyse : un motif de refus, ou le format et les mesures.</summary>
public sealed record AudioAnalysis(string? Rejection, string? Format = null, AudioMeasure? Measure = null, byte[]? FinePeaks = null)
{
    public static AudioAnalysis Refused(string rejection) => new(rejection);
}

/// <summary>La place réservée du disque ne permet pas d'écrire le fichier : à refaire plus tard.</summary>
public sealed class StorageShortageException() : IOException("Place insuffisante sur le disque des sons.");

/// <summary>
/// FFmpeg face à un fichier hostile : formats d'une liste fermée, aucun protocole réseau, durée et mémoire
/// bridées, arguments en liste, jamais par un shell.
/// </summary>
public sealed partial class AudioProbe(IOptions<AudioOptions> options)
{
    private const string Formats = "mp3,wav,flac,aac,ogg";

    /// <summary>Conteneurs d'une prise du navigateur (CHR-07), tels que ffprobe les nomme.</summary>
    private static readonly string[] _takeContainers = ["matroska,webm", "mov,mp4,m4a,3gp,3g2,mj2", "ogg"];

    /// <summary>Fréquence du fichier corrigé.</summary>
    private const int OutputRate = 44100;

    /// <summary>Le limiteur travaille à quatre fois cette fréquence, pour voir les crêtes entre les échantillons.</summary>
    private const int LimiterRate = 4 * OutputRate;

    /// <summary>En dessous, ffprobe devine le format plus qu'il ne le reconnaît.</summary>
    private const int MinProbeScore = 25;

    private const int MinSampleRate = 4000;

    private const int MaxSampleRate = 384_000;

    private const int MaxOutput = 256 * 1024;

    /// <summary>Le bilan de volume est à la fin des messages.</summary>
    private const int KeptMessages = 16 * 1024;

    /// <summary>Lecture, mesure, conversion et pré-écoute d'un fichier reçu.</summary>
    private static readonly TimeSpan _timeout = TimeSpan.FromMinutes(10);

    /// <summary>Large : le rendu de trois heures de son sur un petit serveur doit y tenir.</summary>
    private static readonly TimeSpan _renderTimeout = TimeSpan.FromMinutes(30);

    /// <summary>Communs aux deux outils : ils précèdent le fichier.</summary>
    private static readonly string[] _guards = Guards(Formats);

    /// <summary>WebM et MP4 ne sont ouverts que pour une prise. Aucune référence externe n'est suivie.</summary>
    private static readonly string[] _takeGuards = Guards("matroska,webm,mov,ogg,flac");

    private static string[] Guards(string formats) =>
        ["-max_alloc", "268435456", "-protocol_whitelist", "file,pipe", "-format_whitelist", formats];

    public async Task<AudioAnalysis> AnalyzeAsync(string source, string preview, CancellationToken cancellationToken)
    {
        if (await ProbeAsync(source, cancellationToken) is not { } found)
        {
            return AudioAnalysis.Refused(AudioRejection.NotAudio);
        }

        var (duration, measure, finePeaks) = await MeasureAsync(source, found.SampleRate, null, cancellationToken);
        if (duration > AudioRules.MaxDuration)
        {
            return AudioAnalysis.Refused(AudioRejection.TooLong);
        }

        if (measure is null || duration < TimeSpan.FromMilliseconds(100)
            || !await PreviewAsync(source, preview, cancellationToken))
        {
            return AudioAnalysis.Refused(AudioRejection.NotAudio);
        }

        return new(null, found.Format, measure, finePeaks);
    }

    /// <summary>Forme d'onde fine d'un original déjà vérifié. Nul s'il n'est plus lisible.</summary>
    public async Task<byte[]?> FinePeaksAsync(string source, CancellationToken cancellationToken) =>
        (await MeasureAsync(source, OutputRate, null, cancellationToken)).FinePeaks;

    /// <summary>
    /// Rend une découpe (CHR-08) et sa pré-écoute, au volume de la station. Le volume est mesuré après les coupes :
    /// en retirer une partie change la moyenne. Les blancs restent, les points choisis font foi.
    /// </summary>
    public async Task<AudioMeasure> EditAsync(
        string source,
        AudioEdit edit,
        LoudnessTarget target,
        string output,
        string preview,
        CancellationToken cancellationToken)
    {
        var cut = (await MeasureAsync(source, OutputRate, edit, cancellationToken)).Measure
            ?? throw new InvalidOperationException("Mesure de la découpe impossible.");
        var correction = AudioCorrection.For(cut with { LeadingSilenceMs = 0, TrailingSilenceMs = 0 }, target)
            ?? new(0, cut.DurationMs, null, 0, false);
        return await CorrectAsync(source, cut, correction, target, output, preview, edit, cancellationToken);
    }

    /// <summary>
    /// Remplace une prise du navigateur (WebM, MP4 ou Ogg) par le même son en FLAC, le seul que la suite connaît.
    /// Faux : ce n'est pas une prise lisible. Une prise déjà convertie par une tentative précédente est gardée.
    /// </summary>
    /// <param name="maxBytes">Place que la conversion peut prendre sans entamer la réserve du disque.</param>
    /// <exception cref="StorageShortageException">Cette place ne suffit pas. La prise n'est pas touchée.</exception>
    public async Task<bool> ConvertTakeAsync(string source, long maxBytes, CancellationToken cancellationToken)
    {
        var (code, output, _) = await RunAsync(
            options.Value.FFprobe,
            ["-v", "error", .. _takeGuards, "-show_entries", "format=format_name:stream=codec_type,codec_name",
                "-of", "json", source],
            cancellationToken);
        if (code != 0)
        {
            return false;
        }

        using var json = JsonDocument.Parse(output);
        if (!json.RootElement.TryGetProperty("format", out var format)
            || !json.RootElement.TryGetProperty("streams", out var streams))
        {
            return false;
        }

        var name = format.GetProperty("format_name").GetString()!;
        if (name == "flac")
        {
            return true;
        }

        // Un seul flux, et du son : une vidéo renommée n'est pas une prise.
        if (!_takeContainers.Contains(name) || streams.GetArrayLength() != 1
            || !streams[0].TryGetProperty("codec_name", out var codec)
            || codec.GetString() is not ("opus" or "vorbis" or "aac"))
        {
            return false;
        }

        if (maxBytes <= 0)
        {
            throw new StorageShortageException();
        }

        var partial = source + ".part";
        try
        {
            var limit = ((int)AudioRules.MaxDuration.TotalSeconds + 1).ToString(CultureInfo.InvariantCulture);
            var (converted, _, _) = await RunAsync(
                options.Value.FFmpeg,
                ["-v", "error", "-nostdin", "-y", .. _takeGuards, "-i", source, "-map", "0:a:0", "-vn",
                    "-map_metadata", "-1", "-threads", "1", "-t", limit, "-sample_fmt", "s16",
                    "-fs", maxBytes.ToString(CultureInfo.InvariantCulture), "-f", "flac", partial],
                cancellationToken);
            if (converted != 0)
            {
                return false;
            }

            // FFmpeg s'arrête à la limite sans le signaler : le fichier serait coupé.
            if (new FileInfo(partial).Length >= maxBytes)
            {
                throw new StorageShortageException();
            }

            File.Move(partial, source, overwrite: true);
            return true;
        }
        finally
        {
            File.Delete(partial);
        }
    }

    /// <summary>
    /// Écrit la version corrigée et sa pré-écoute, puis la mesure. L'original n'est que lu. Avec une découpe,
    /// <paramref name="original"/> et la correction portent sur le son déjà coupé.
    /// </summary>
    public async Task<AudioMeasure> CorrectAsync(
        string source,
        AudioMeasure original,
        AudioCorrection correction,
        LoudnessTarget target,
        string output,
        string preview,
        AudioEdit? edit,
        CancellationToken cancellationToken)
    {
        var partial = output + ".part";
        try
        {
            var ceiling = target.PeakDb;
            var result = await RenderAsync(source, edit, correction, ceiling, partial, cancellationToken);

            // Le limiteur baisse le volume, et une crête peut renaître au retour à 44,1 kHz : un second rendu suffit.
            var adjusted = correction.Adjusted(original, result, target);
            var excess = (result.PeakDb ?? ceiling) - ceiling;
            if (adjusted != correction || excess > 0)
            {
                adjusted = adjusted with { Limit = adjusted.Limit || excess > 0 };
                result = await RenderAsync(
                    source, edit, adjusted, ceiling - Math.Max(excess, 0), partial, cancellationToken);
            }

            File.Move(partial, output, overwrite: true);
            return await PreviewAsync(output, preview, cancellationToken)
                ? result
                : throw new InvalidOperationException("Pré-écoute de la version corrigée impossible.");
        }
        finally
        {
            File.Delete(partial);
        }
    }

    private async Task<AudioMeasure> RenderAsync(
        string source,
        AudioEdit? edit,
        AudioCorrection correction,
        double ceilingDb,
        string output,
        CancellationToken cancellationToken)
    {
        var filters = new List<string>
        {
            "aformat=sample_fmts=fltp:channel_layouts=stereo",
            Invariant($"atrim=start={correction.StartMs / 1000.0:F3}:end={correction.EndMs / 1000.0:F3}"),
            "asetpts=PTS-STARTPTS",
        };
        if (correction.SilentChannel is { } silent)
        {
            var live = silent == AudioChannel.Left ? "c1" : "c0";
            filters.Add($"pan=stereo|c0={live}|c1={live}");
        }

        filters.Add(Invariant($"volume={correction.GainDb:F2}dB"));
        if (correction.Limit)
        {
            // 0,3 dB de marge pour le retour à la fréquence de sortie.
            var limit = Math.Pow(10, (ceilingDb - 0.3) / 20);
            filters.Add(Invariant($"aresample={LimiterRate}"));
            filters.Add(Invariant($"alimiter=limit={limit:F4}:level=0:attack=5:release=50:latency=1"));
        }

        filters.Add(Invariant($"aresample={OutputRate}:osf=s16:dither_method=triangular"));
        var (code, _, _) = await RunAsync(
            options.Value.FFmpeg,
            ["-v", "error", "-nostdin", "-y", .. _guards, "-i", source, .. Filters(edit, string.Join(',', filters)), "-vn",
                "-map_metadata", "-1", "-threads", "1", "-f", "flac", output],
            cancellationToken,
            limit: _renderTimeout);
        var measure = code == 0 ? (await MeasureAsync(output, OutputRate, null, cancellationToken)).Measure : null;
        return measure ?? throw new InvalidOperationException("Rendu de la version corrigée impossible.");
    }

    private static string[] Filters(AudioEdit? edit, string chain) =>
        edit is null
            ? ["-map", "0:a:0", "-af", chain]
            : ["-filter_complex", $"{Cut(edit)},{chain}[out]", "-map", "[out]"];

    /// <summary>
    /// Morceaux gardés mis bout à bout, puis fondus. Le temps est recompté sur les échantillons, comme le fait
    /// <see cref="SampleScan"/> : les points tombent là où la forme d'onde les montre.
    /// </summary>
    private static string Cut(AudioEdit edit)
    {
        var pieces = edit.Pieces();
        var graph = new StringBuilder("[0:a:0]aformat=sample_fmts=fltp:channel_layouts=stereo,asetpts=N/SR/TB,");
        graph.Append(CultureInfo.InvariantCulture, $"asplit={pieces.Count}");
        for (var i = 0; i < pieces.Count; i++)
        {
            graph.Append(CultureInfo.InvariantCulture, $"[in{i}]");
        }

        for (var i = 0; i < pieces.Count; i++)
        {
            var (start, end) = (pieces[i].StartMs, pieces[i].EndMs);
            graph.Append(CultureInfo.InvariantCulture,
                $";[in{i}]atrim=start={Seconds(start)}:end={Seconds(end)},asetpts=PTS-STARTPTS");
            Fade(graph, "in", 0, i > 0 ? AudioEdit.JoinFadeMs : 0);
            Fade(graph, "out", end - start - AudioEdit.JoinFadeMs, i < pieces.Count - 1 ? AudioEdit.JoinFadeMs : 0);
            graph.Append(CultureInfo.InvariantCulture, $"[piece{i}]");
        }

        graph.Append(';');
        for (var i = 0; i < pieces.Count; i++)
        {
            graph.Append(CultureInfo.InvariantCulture, $"[piece{i}]");
        }

        graph.Append(CultureInfo.InvariantCulture, $"concat=n={pieces.Count}:v=0:a=1");
        Fade(graph, "in", 0, edit.FadeInMs);
        Fade(graph, "out", edit.DurationMs - edit.FadeOutMs, edit.FadeOutMs);
        return graph.ToString();

        static void Fade(StringBuilder graph, string kind, int startMs, int lengthMs)
        {
            if (lengthMs > 0)
            {
                graph.Append(CultureInfo.InvariantCulture,
                    $",afade=t={kind}:st={Seconds(startMs)}:d={Seconds(lengthMs)}");
            }
        }

        static string Seconds(int ms) => Invariant($"{ms / 1000.0:F3}");
    }

    /// <summary>Écrit à côté puis renommé : une pré-écoute n'est jamais servie à moitié.</summary>
    private async Task<bool> PreviewAsync(string source, string preview, CancellationToken cancellationToken)
    {
        var partial = preview + ".part";
        var (code, _, _) = await RunAsync(
            options.Value.FFmpeg,
            ["-v", "error", "-nostdin", "-y", .. _guards, "-i", source, "-map", "0:a:0", "-vn",
                "-map_metadata", "-1", "-threads", "1", "-ac", "2", "-ar", "44100", "-b:a", "128k", "-f", "mp3",
                partial],
            cancellationToken);
        if (code != 0)
        {
            File.Delete(partial);
            return false;
        }

        File.Move(partial, preview, overwrite: true);
        return true;
    }

    private async Task<(string Format, int SampleRate)?> ProbeAsync(string source, CancellationToken cancellationToken)
    {
        var (code, output, _) = await RunAsync(
            options.Value.FFprobe,
            ["-v", "error", .. _guards, "-show_entries",
                "format=format_name,probe_score:stream=codec_type,codec_name,sample_rate",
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
        var stream = streams.EnumerateArray()
            .FirstOrDefault(s => s.TryGetProperty("codec_type", out var type) && type.GetString() == "audio");
        if (stream.ValueKind == JsonValueKind.Undefined
            || !stream.TryGetProperty("codec_name", out var codecName)
            || !stream.TryGetProperty("sample_rate", out var rate)
            || !int.TryParse(rate.GetString(), CultureInfo.InvariantCulture, out var sampleRate)
            || sampleRate is < MinSampleRate or > MaxSampleRate)
        {
            return null;
        }

        var codec = codecName.GetString();
        var allowed = codec is "mp3" or "flac" or "aac" or "vorbis" or "opus"
            || codec?.StartsWith("pcm_", StringComparison.Ordinal) == true;
        return allowed && Formats.Split(',').Contains(name) ? (name, sampleRate) : null;
    }

    /// <summary>
    /// Décode tout le son en stéréo, à sa fréquence : durée réelle, forme d'onde, blancs, saturation et canal muet
    /// lus sur les échantillons, volume et crête vraie donnés par FFmpeg. L'en-tête n'est jamais cru.
    /// </summary>
    private async Task<(TimeSpan Duration, AudioMeasure? Measure, byte[]? FinePeaks)> MeasureAsync(
        string source, int sampleRate, AudioEdit? edit, CancellationToken cancellationToken)
    {
        var limit = ((int)AudioRules.MaxDuration.TotalSeconds + 1).ToString(CultureInfo.InvariantCulture);
        var scan = new SampleScan(sampleRate);
        var (code, _, messages) = await RunAsync(
            options.Value.FFmpeg,
            ["-hide_banner", "-nostats", "-v", "info", "-nostdin", .. _guards, "-i", source,
                .. Filters(edit, "aformat=channel_layouts=stereo,ebur128=peak=true:framelog=quiet"), "-vn",
                "-threads", "1", "-t", limit,
                "-ac", "2", "-ar", sampleRate.ToString(CultureInfo.InvariantCulture), "-f", "f32le", "pipe:1"],
            cancellationToken,
            scan.ReadAsync);
        if (code != 0 || scan.Frames == 0)
        {
            return (scan.Duration, null, null);
        }

        // Le dernier bilan est celui du filtre : les titres du fichier, écrits par l'expéditeur, sont affichés avant.
        var summary = messages[Math.Max(messages.LastIndexOf("Summary:", StringComparison.Ordinal), 0)..];
        var lufs = Number(LoudnessLine().Match(summary));
        var peak = Number(PeakLine().Match(summary));
        return (scan.Duration, scan.ToMeasure(lufs > SilentLufs ? lufs : null, peak), scan.FinePeaks());
    }

    /// <summary>Valeur que FFmpeg donne quand rien ne dépasse le seuil de mesure.</summary>
    private const double SilentLufs = -69.9;

    [GeneratedRegex(@"\bI:\s+(-?[0-9.]+) LUFS")]
    private static partial Regex LoudnessLine();

    [GeneratedRegex(@"\bPeak:\s+(-?[0-9.]+) dBFS")]
    private static partial Regex PeakLine();

    /// <summary>Nul pour « -inf » et « nan ».</summary>
    private static double? Number(Match match) =>
        double.TryParse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static async Task<(int Code, string Output, string Messages)> RunAsync(
        string tool,
        IEnumerable<string> arguments,
        CancellationToken cancellationToken,
        Func<Stream, CancellationToken, Task>? read = null,
        TimeSpan? limit = null)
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

        YieldToTheAir(process);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit ?? _timeout);
        try
        {
            // Les messages sont lus pour ne pas bloquer le processus, et jamais journalisés.
            var errors = TailAsync(process.StandardError, timeout.Token);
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

            var messages = await errors;
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, output, messages);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (-1, string.Empty, string.Empty);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
    }

    /// <summary>L'antenne d'abord : le serveur est partagé, l'encodage d'AzuraCast passe avant nos calculs.</summary>
    private static void YieldToTheAir(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // Déjà terminé : il n'y a plus rien à céder.
        }
    }

    /// <summary>Garde la fin du texte seulement : un fichier abîmé peut en produire sans limite.</summary>
    private static async Task<string> TailAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var tail = new StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer, cancellationToken)) > 0)
        {
            tail.Append(buffer, 0, read);
            if (tail.Length > KeptMessages)
            {
                tail.Remove(0, tail.Length - KeptMessages);
            }
        }

        return tail.ToString();
    }
}
