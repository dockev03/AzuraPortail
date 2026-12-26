namespace AzuraPortail.Core.Audio;

/// <summary>Suivi du rendu d'une découpe. Sans lui, le son garde ses versions et reste diffusable.</summary>
public static class AudioEditStatus
{
    public const string Rendering = "rendering";
    public const string Failed = "failed";
}

/// <summary>Passage retiré, en millisecondes de l'original.</summary>
public readonly record struct AudioCut(int StartMs, int EndMs);

/// <summary>
/// Découpe simple (CHR-08) : début, fin, coupes internes et fondus. Les points visent toujours l'original, qui n'est
/// que lu : une découpe se reprend donc sans perte.
/// </summary>
public sealed record AudioEdit(int StartMs, int EndMs, IReadOnlyList<AudioCut> Cuts, int FadeInMs, int FadeOutMs)
{
    public const int MaxCuts = 50;

    /// <summary>Durée gardée, au moins.</summary>
    public const int MinDurationMs = 1000;

    public const int MaxFadeMs = 30_000;

    /// <summary>Fondu à chaque raccord : il évite un clic et ne s'entend pas.</summary>
    public const int JoinFadeMs = 5;

    /// <summary>Morceau gardé entre deux coupes : la place de ses deux raccords.</summary>
    public const int MinPieceMs = 2 * JoinFadeMs;

    /// <summary>Morceaux gardés, dans l'ordre.</summary>
    public IReadOnlyList<AudioCut> Pieces()
    {
        var pieces = new List<AudioCut>(Cuts.Count + 1);
        var from = StartMs;
        foreach (var cut in Cuts)
        {
            pieces.Add(new(from, cut.StartMs));
            from = cut.EndMs;
        }

        pieces.Add(new(from, EndMs));
        return pieces;
    }

    /// <summary>Durée du résultat. N'a de sens que sur une découpe valable.</summary>
    public int DurationMs => EndMs - StartMs - Cuts.Sum(c => c.EndMs - c.StartMs);

    /// <summary>
    /// Points dans l'ordre, dans le son, sans chevauchement, et au moins un changement. Rien n'est réparé ici :
    /// l'interface envoie des points déjà rangés.
    /// </summary>
    public bool IsValidFor(int originalMs) =>
        Cuts is { Count: <= MaxCuts }
        && StartMs >= 0 && EndMs <= originalMs && StartMs < EndMs
        && FadeInMs is >= 0 and <= MaxFadeMs && FadeOutMs is >= 0 and <= MaxFadeMs
        && Cuts.All(c => c.StartMs >= StartMs && c.StartMs < c.EndMs && c.EndMs <= EndMs)
        && Pieces().All(p => (long)p.EndMs - p.StartMs >= MinPieceMs)
        && DurationMs >= MinDurationMs && FadeInMs + FadeOutMs <= DurationMs
        && (StartMs > 0 || EndMs < originalMs || Cuts.Count > 0 || FadeInMs > 0 || FadeOutMs > 0);
}
