using AzuraPortail.Core.Ads;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Ads;

/// <summary>Règle en vigueur pour un secteur : celle de la station, sinon la règle livrée.</summary>
public sealed record SectorRule(
    string Sector,
    IReadOnlyList<DayWindow> Forbidden,
    string? Mention,
    Guid? ConfirmedById,
    DateTimeOffset? ConfirmedAt)
{
    /// <summary>Une règle qui contraint quelque chose reste « à confirmer » jusqu'à ce qu'un admin la valide.</summary>
    public bool NeedsConfirmation => ConfirmedAt is null && (Forbidden.Count > 0 || Mention is not null);
}

public sealed class AdRuleBook(PortalDbContext db)
{
    public async Task<SectorRule> OfAsync(string sector, CancellationToken cancellationToken) =>
        await db.AdSectorRules.AsNoTracking().Include(r => r.Windows)
            .SingleOrDefaultAsync(r => r.Sector == sector, cancellationToken) is { } rule
            ? From(rule)
            : Default(sector);

    public async Task<IReadOnlyList<SectorRule>> AllAsync(CancellationToken cancellationToken)
    {
        var saved = await db.AdSectorRules.AsNoTracking().Include(r => r.Windows)
            .ToDictionaryAsync(r => r.Sector, cancellationToken);
        return [.. AdSector.All.Select(s => saved.TryGetValue(s, out var rule) ? From(rule) : Default(s))];
    }

    public static SectorRule Default(string sector) => new(
        sector,
        AdSectorDefaults.Forbidden(sector),
        sector == AdSectorDefaults.Alcohol ? ServerTexts.Get("ad_rule.alcohol.mention") : null,
        null,
        null);

    private static SectorRule From(AdSectorRule rule) => new(
        rule.Sector,
        [.. rule.Windows.OrderBy(w => w.Start).ThenBy(w => w.Days).Select(w => new DayWindow(w.Days, w.Start, w.End))],
        rule.Mention,
        rule.ConfirmedById,
        rule.ConfirmedAt);
}
