namespace AzuraPortail.Core.Ads;

/// <summary>Quand un passage de spot compte (PUB-08, ADR-44).</summary>
public static class AdAiring
{
    public const int DefaultMinPercent = 95;
    public const int LowestMinPercent = 50;

    /// <summary>AzuraCast arrondit le début et la fin d'un passage à la seconde.</summary>
    private const int RoundingMs = 1000;

    /// <summary>Vrai si le spot a duré au moins <paramref name="minPercent"/> % de sa durée, à l'arrondi près.</summary>
    public static bool Counts(int playedMs, int durationMs, int minPercent) =>
        playedMs > 0 && (playedMs + RoundingMs) * 100L >= (long)durationMs * minPercent;
}
