namespace AzuraPortail.Core.Ads;

/// <summary>Règles livrées d'office, à faire confirmer par la station. Seul l'alcool en a une.</summary>
public static class AdSectorDefaults
{
    public const string Alcohol = "alcohol";

    private const int Wednesday = 1 << (int)DayOfWeek.Wednesday;

    /// <summary>
    /// Interdictions, complément des heures permises à la radio : 0h à 17h, et 0h à 7h le mercredi (article
    /// R3323-1 du Code de la santé publique).
    /// </summary>
    public static IReadOnlyList<DayWindow> Forbidden(string sector) => sector == Alcohol
        ?
        [
            new(0b111_1111 & ~Wednesday, new TimeOnly(17, 0), TimeOnly.MinValue),
            new(Wednesday, new TimeOnly(7, 0), TimeOnly.MinValue),
        ]
        : [];
}
