using AzuraPortail.Core.Recordings;

namespace AzuraPortail.Core.Playout;

/// <summary>Son demandé par un module. <paramref name="MediaRef"/> : identifiant unique AzuraCast.</summary>
public sealed record PlayoutSound(
    string MediaRef, string Title, string? Artist, TimeSpan Duration, Guid? AudioVersionId = null)
{
    /// <summary>Calage de cette voix, dans une émission préparée.</summary>
    public VoiceMix? Mix { get; init; }

    public Guid? PreparedItemId { get; init; }

    public Guid? RecordingPartId { get; init; }
}

/// <summary>Ce qu'un module (chroniques, publicité, musique) publie dans le plan.</summary>
public sealed record PlayoutRequest(
    string Source,
    string Label,
    DateTimeOffset DueAt,
    DateTimeOffset WindowEnd,
    string Mode,
    IReadOnlyList<PlayoutSound> Media,
    Guid? VoiceTrackId = null,
    Guid? PreparedShowId = null,
    Guid? RecordingId = null,
    AiringPlan? Airing = null);

/// <summary>Codes d'erreur stables du plan de diffusion.</summary>
public static class PlayoutErrors
{
    public const string UnknownKind = "playout_unknown_kind";
    public const string NoMedia = "playout_no_media";
    public const string InvalidMedia = "playout_invalid_media";
    public const string InvalidWindow = "playout_invalid_window";
    public const string WindowTooShort = "playout_window_too_short";
    public const string WindowPassed = "playout_window_passed";
    public const string RepeatedTitle = "playout_repeated_title";
    public const string NotFound = "playout_not_found";
    public const string AlreadyStarted = "playout_already_started";
    public const string Unreachable = "playout_unreachable";
    public const string StudioSilent = "playout_studio_silent";
}

public sealed class PlayoutException(string code, Exception? inner = null) : Exception(code, inner)
{
    public string Code { get; } = code;
}

public static class PlayoutRules
{
    public const int MaxLabelLength = 200;
    public const int MaxTitleLength = 300;
    public const int MaxMediaRefLength = 64;

    /// <summary>Limite du plugin, par élément.</summary>
    public const int MaxMedia = 500;

    /// <summary>Le plugin contrôle les heures strictes une fois par minute (ADR-26).</summary>
    public static readonly TimeSpan MinStrictWindow = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan _maxDuration = TimeSpan.FromHours(24);

    /// <summary>
    /// Heure stricte, puis écran pub, chronique (ou son de secours, qui la remplace), horloge musicale.
    /// Null si la source ou le mode est inconnu.
    /// </summary>
    public static int? PriorityOf(string source, string mode)
    {
        int? rank = source switch
        {
            PlayoutSource.AdBreak => 80,
            PlayoutSource.Segment or PlayoutSource.Fallback => 60,
            PlayoutSource.Clock => 20,
            PlayoutSource.VoiceTrack when mode == PlayoutMode.Soft => 40,
            PlayoutSource.Show when mode == PlayoutMode.Soft => 30,
            _ => null,
        };
        return mode switch
        {
            PlayoutMode.Soft => rank,
            PlayoutMode.Strict when rank is not null => 100,
            _ => null,
        };
    }

    /// <summary>Code d'erreur, ou null si la demande est valable.</summary>
    public static string? Check(PlayoutRequest request, DateTimeOffset now)
    {
        if (PriorityOf(request.Source, request.Mode) is null)
        {
            return PlayoutErrors.UnknownKind;
        }

        if (request.Media.Count == 0)
        {
            return PlayoutErrors.NoMedia;
        }

        if (request.Source == PlayoutSource.VoiceTrack && (request.VoiceTrackId is null || !IsVoiceTrack(request.Media)))
        {
            return PlayoutErrors.InvalidMedia;
        }

        if (request.Source == PlayoutSource.Show && !(request.RecordingId is null
                ? request.PreparedShowId is not null && IsShow(request.Media)
                : request.Airing is not null && IsRecording(request.Media)))
        {
            return PlayoutErrors.InvalidMedia;
        }

        if (request.Media.Any(sound => sound.MediaRef.Length is 0 or > MaxMediaRefLength
            || sound.Duration < TimeSpan.FromMilliseconds(1) || sound.Duration > _maxDuration))
        {
            return PlayoutErrors.InvalidMedia;
        }

        if (request.WindowEnd < request.DueAt)
        {
            return PlayoutErrors.InvalidWindow;
        }

        if (request.Mode == PlayoutMode.Strict && request.WindowEnd - request.DueAt < MinStrictWindow)
        {
            return PlayoutErrors.WindowTooShort;
        }

        if (request.WindowEnd <= now)
        {
            return PlayoutErrors.WindowPassed;
        }

        // AzuraCast n'inscrit pas dans l'historique un titre identique au précédent : il serait sans preuve.
        return request.Media.Zip(request.Media.Skip(1)).Any(pair => IsSameTitle(pair.First, pair.Second))
            ? PlayoutErrors.RepeatedTitle
            : null;
    }

    /// <summary>
    /// Même rang et diffusions prévues qui se chevauchent. Deux rangs différents ne sont pas en conflit :
    /// la priorité tranche.
    /// </summary>
    public static bool InConflict(PlayoutItem a, PlayoutItem b) =>
        a.Id != b.Id
        && a.Priority == b.Priority
        && a.DueAt < b.DueAt + b.Duration
        && b.DueAt < a.DueAt + a.Duration;

    /// <summary>Une voix, ou un titre, une voix et un titre. Seule la voix vient du portail.</summary>
    private static bool IsVoiceTrack(IReadOnlyList<PlayoutSound> media) =>
        media is [_] or [{ AudioVersionId: null }, { AudioVersionId: not null }, { AudioVersionId: null }];

    /// <summary>Des titres, et des voix chacune entre deux titres.</summary>
    private static bool IsShow(IReadOnlyList<PlayoutSound> media) =>
        media.Count <= MaxMedia
        && media[0].AudioVersionId is null && media[^1].AudioVersionId is null
        && !media.Zip(media.Skip(1)).Any(p => p.First.AudioVersionId is not null && p.Second.AudioVersionId is not null);

    /// <summary>Des parties, toutes venues du portail.</summary>
    private static bool IsRecording(IReadOnlyList<PlayoutSound> media) =>
        media.Count <= RecordingRules.MaxParts && media.All(s => s.AudioVersionId is not null);

    public static bool IsSameTitle(PlayoutSound a, PlayoutSound b) => Key(a) == Key(b);

    // Plus large que la comparaison d'AzuraCast : casse, espaces et ponctuation ne distinguent pas deux titres.
    private static (string Title, string Artist) Key(PlayoutSound sound) =>
        (Normalize(sound.Title), Normalize(sound.Artist));

    private static string Normalize(string? text) =>
        string.Concat((text ?? string.Empty).Where(char.IsLetterOrDigit)).ToUpperInvariant();
}
