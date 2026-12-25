using AzuraPortail.Core.Time;

namespace AzuraPortail.Core.Ads;

/// <summary>
/// Placement automatique (PUB-04, ADR-43). Fonction pure : ni base, ni heure du système, ni hasard. L'ordre des
/// entrées ne compte pas.
/// </summary>
public sealed class PlacementEngine
{
    /// <summary>Jours placés d'avance, aujourd'hui compris.</summary>
    public const int HorizonDays = 28;

    /// <summary>À moins de ce délai, un écran est gelé.</summary>
    public static readonly TimeSpan Freeze = TimeSpan.FromMinutes(30);

    /// <summary>Déplacements essayés pour faire de la place, par calcul.</summary>
    private const int MaxSwapTries = 5_000;

    /// <summary>Avance d'un passage au suivant dans sa part de période : les heures varient sans hasard.</summary>
    private const double GoldenRatio = 0.6180339887498949;

    private readonly StationClock _clock;
    private readonly PlacementInput _input;
    private readonly List<Slot> _slots;
    private readonly List<Need> _needs;
    private readonly Dictionary<(string Sector, Slot Slot), bool> _forbidden = [];
    private readonly List<RejectedSpot> _rejected = [];
    private int _swapTries;

    private PlacementEngine(PlacementInput input, StationClock clock)
    {
        _input = input;
        _clock = clock;
        _slots = [.. input.Breaks.OrderBy(b => b.DueAt).ThenBy(b => b.Time).ThenBy(b => b.TemplateId)
            .Select(b => new Slot(b))];
        var manual = SeatManual();
        _needs = [.. input.Campaigns.OrderBy(c => c.Id).Select(c => Prepare(c, [.. manual.Where(m => m.Campaign == c)]))];
        foreach (var seat in manual)
        {
            var need = _needs.First(n => n.Campaign == seat.Campaign);
            seat.Slot.Entries.Add(new Entry(need, seat.Spot, 0, seat.MakesGoodId, IsManual: true));
        }
    }

    /// <summary>Même secteur, sauf « autre », qui ne dit rien du métier (ADR-43).</summary>
    public static bool AreCompetitors(string sector, string other) => sector == other && sector != AdSector.Other;

    public static PlacementResult Run(PlacementInput input, StationClock clock) =>
        new PlacementEngine(input, clock).Run();

    private PlacementResult Run()
    {
        while (Next() is { } need)
        {
            need.IsStuck = !TryPlace(need);
        }

        foreach (var need in _needs.Where(n => n.Missing > 0).OrderByDescending(n => n.Tightness)
            .ThenByDescending(n => n.Campaign.Priority).ThenBy(n => n.Campaign.Id))
        {
            // Un échange a pu libérer une place : on réessaie d'abord simplement.
            while (need.Missing > 0 && (TryPlace(need) || TrySwap(need)))
            {
            }
        }

        return new(Placed(), [.. _needs.Where(n => n.Missing > 0)
            .Select(n => new PlacementShortfall(
                n.Campaign.Id, n.Missing, Explain(n.Campaign), n.Unreplaced))], _rejected);
    }

    /// <summary>
    /// Les passages à la main d'abord : ils prennent leur place avant l'automate, après contrôle des mêmes règles dures.
    /// </summary>
    private List<Seat> SeatManual()
    {
        var seats = new List<Seat>();
        var campaigns = _input.Campaigns.ToDictionary(c => c.Id);
        foreach (var (slot, manual) in _slots
            .SelectMany(slot => (slot.Break.Manual ?? []).Select(manual => (slot, manual)))
            .OrderBy(m => m.manual.At))
        {
            campaigns.TryGetValue(manual.CampaignId, out var campaign);
            var spot = campaign?.Spots.FirstOrDefault(
                s => s.Id == manual.SpotId && s.IsValidOn(slot.Break.Date));
            var taken = seats.Where(s => s.Slot == slot).ToList();
            var reason = campaign is null ? PlacementReason.Campaign
                : spot is null ? PlacementReason.NoSpot
                : campaign.AlreadyPlaced + seats.Count(s => s.Campaign == campaign) >= campaign.PlannedAirings
                    ? PlacementReason.Quota
                : ManualReason(campaign, spot, slot, taken);
            if (reason is null)
            {
                seats.Add(new Seat(slot, campaign!, spot!, manual.MakesGoodId));
            }
            else
            {
                _rejected.Add(new(slot.Break.TemplateId, slot.Break.Date, manual.CampaignId, reason));
            }
        }

        return seats;
    }

    private string? ManualReason(PlacementCampaign campaign, PlacementSpot spot, Slot slot, List<Seat> taken)
    {
        if (StaticReason(campaign, slot) is { } reason)
        {
            return reason;
        }

        var occupants = (slot.Break.Kept ?? []).Concat(taken.Select(s => new KeptPlacement(
            s.Campaign.Id, s.Campaign.AdvertiserId, s.Campaign.Sector, s.Spot.DurationMs))).ToList();
        if (Conflict(campaign, occupants) is { } conflict)
        {
            return conflict;
        }

        return spot.DurationMs > slot.Break.SpotRoomMs ? PlacementReason.TooLong
            : spot.DurationMs > slot.Break.SpotRoomMs - occupants.Sum(o => (long)o.DurationMs) ? PlacementReason.Full
            : null;
    }

    /// <summary>Un passage à la fois : campagne la plus contrainte, puis la plus en retard, puis la plus prioritaire.</summary>
    private Need? Next() => _needs.Where(n => n.Missing > 0 && !n.IsStuck)
        .OrderByDescending(n => n.Tightness).ThenByDescending(n => n.Lateness)
        .ThenByDescending(n => n.Campaign.Priority).ThenBy(n => n.Campaign.Id)
        .FirstOrDefault();

    /// <summary>Écrans possibles d'une campagne, et sa part de passages d'ici la fin de l'horizon.</summary>
    private Need Prepare(PlacementCampaign campaign, List<Seat> manual)
    {
        long total = 0, horizon = 0;
        var usable = new List<Candidate>();
        foreach (var slot in _slots)
        {
            if (StaticReason(campaign, slot) is not null)
            {
                continue;
            }

            var weight = WeightOf(campaign, slot.Break);
            total += weight;
            if (slot.Break.Date <= _input.Until)
            {
                usable.Add(new Candidate(slot, horizon, horizon + weight));
                horizon += weight;
            }
        }

        long remaining = Math.Max(0, campaign.PlannedAirings - campaign.AlreadyPlaced);
        if (total == 0)
        {
            // Aucun écran possible : la part se compte en jours, pour annoncer le manque.
            var first = campaign.StartDate > _input.Today ? campaign.StartDate : _input.Today;
            var last = campaign.EndDate < _input.Until ? campaign.EndDate : _input.Until;
            total = Math.Max(1, campaign.EndDate.DayNumber - first.DayNumber + 1);
            horizon = Math.Max(0, last.DayNumber - first.DayNumber + 1);
        }

        // Un manqué s'ajoute à la part de l'horizon : son rattrapage n'attend pas, et le reste ne bouge pas. Celui
        // qu'un passage à la main rattrape déjà ne revient pas.
        var covered = manual.Select(m => m.MakesGoodId).OfType<Guid>().ToHashSet();
        remaining = Math.Max(0, remaining - covered.Count);
        var byHand = manual.Count(m => m.MakesGoodId is null);
        List<MissedAiring> missed = [.. (campaign.Missed ?? []).Where(m => !covered.Contains(m.Id))
            .Take((int)Math.Max(0, remaining - byHand))];
        remaining -= missed.Count;
        // Les passages à la main sont dans l'horizon : ils comptent dans sa part, sans s'y ajouter.
        var share = (int)(((remaining * horizon) + total - 1) / total);
        return new Need(campaign, usable, horizon, Math.Max(0, share - byHand), missed, manual.Count);
    }

    /// <summary>Ce qui écarte un écran quoi que fassent les autres campagnes. Nul : possible.</summary>
    private string? StaticReason(PlacementCampaign campaign, Slot slot)
    {
        var screen = slot.Break;
        if (screen.Date < campaign.StartDate || screen.Date > campaign.EndDate || WeightOf(campaign, screen) == 0)
        {
            return PlacementReason.Window;
        }

        if (screen.Issue is not null)
        {
            return screen.Issue;
        }

        if (IsForbidden(campaign.Sector, slot))
        {
            return PlacementReason.Sector;
        }

        var spots = campaign.Spots.Where(s => s.IsValidOn(screen.Date)).ToList();
        return spots.Count == 0 ? PlacementReason.NoSpot
            : spots.All(s => s.DurationMs > screen.SpotRoomMs) ? PlacementReason.TooLong
            : screen.IsFrozen ? PlacementReason.Frozen
            : null;
    }

    private static int WeightOf(PlacementCampaign campaign, PlacementBreak screen) =>
        campaign.Windows.Where(w => w.Window.Covers(screen.Date.DayOfWeek, screen.Time))
            .Select(w => w.Weight).DefaultIfEmpty().Max();

    private bool IsForbidden(string sector, Slot slot)
    {
        if (!_forbidden.TryGetValue((sector, slot), out var forbidden))
        {
            forbidden = _input.Forbidden.TryGetValue(sector, out var windows)
                && AdBreakRules.IsForbidden(windows, slot.Break.DueAt, slot.Break.Tolerance, slot.Break.Maximum, _clock);
            _forbidden[(sector, slot)] = forbidden;
        }

        return forbidden;
    }

    /// <summary>
    /// L'écran libre le plus proche de l'heure idéale du passage. Cette heure est prise dans la part de période qui
    /// lui revient : le rythme est tenu, et les passages s'étalent sur la journée. Les rattrapages viennent ensuite.
    /// </summary>
    private bool TryPlace(Need need)
    {
        var number = need.Campaign.AlreadyPlaced + need.Manual + need.Placed;
        if (need.Placed >= need.Goal)
        {
            return false;
        }

        var share = (need.Phase + (number * GoldenRatio)) % 1;
        var missed = need.NextMissed;
        var slots = missed is null
            ? need.Nearest((need.Placed + share) / need.RegularGoal * need.TotalWeight)
            : need.ForMissed(missed);
        foreach (var slot in slots)
        {
            if (JoinWith(need, slot, number, without: null) is { } spot)
            {
                slot.Entries.Add(new Entry(need, spot, number, missed?.Id));
                need.Placed++;
                return true;
            }
        }

        return false;
    }

    /// <summary>Déplace un passage d'une autre campagne, s'il a sa place ailleurs et libère celle qu'il faut.</summary>
    private bool TrySwap(Need need)
    {
        var number = need.Campaign.AlreadyPlaced + need.Manual + need.Placed;
        var missed = need.NextMissed;
        foreach (var slot in missed is null ? need.Candidates.Select(c => c.Slot) : need.ForMissed(missed))
        {
            foreach (var entry in slot.Entries)
            {
                if (_swapTries >= MaxSwapTries)
                {
                    return false;
                }

                _swapTries++;
                if (entry.IsManual || entry.Need == need || JoinWith(need, slot, number, entry) is not { } spot)
                {
                    continue;
                }

                var from = entry.Need.Candidates.Find(c => c.Slot == slot)!;
                foreach (var target in entry.Need.Nearest((from.Start + from.End) / 2.0))
                {
                    if (target != slot && JoinWith(entry.Need, target, entry.Number, null) is { } moved)
                    {
                        slot.Entries.Remove(entry);
                        target.Entries.Add(entry with { Spot = moved });
                        slot.Entries.Add(new Entry(need, spot, number, missed?.Id));
                        need.Placed++;
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>Le spot à placer dans cet écran, ou null si une contrainte l'interdit.</summary>
    private static PlacementSpot? JoinWith(Need need, Slot slot, int number, Entry? without) =>
        Conflict(need.Campaign, slot, without) is null
            ? need.SpotFor(number, slot.Break.Date, slot.RoomMs + (without?.Spot.DurationMs ?? 0))
            : null;

    private static string? Conflict(PlacementCampaign campaign, Slot slot, Entry? without) =>
        slot.Break.Excluded?.Contains(campaign.Id) == true
            ? PlacementReason.Excluded
            : Conflict(campaign, slot.Occupants(without));

    private static string? Conflict(PlacementCampaign campaign, IEnumerable<KeptPlacement> occupants)
    {
        string? reason = null;
        foreach (var (id, advertiser, sector, _) in occupants)
        {
            if (id == campaign.Id)
            {
                return PlacementReason.Used;
            }

            if (advertiser == campaign.AdvertiserId)
            {
                reason = PlacementReason.Advertiser;
            }
            else if (AreCompetitors(sector, campaign.Sector))
            {
                reason ??= PlacementReason.Competitor;
            }
        }

        return reason;
    }

    /// <summary>Un motif par écran de l'horizon qui tombe dans la période de la campagne.</summary>
    private SortedDictionary<string, int> Explain(PlacementCampaign campaign)
    {
        var reasons = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var slot in _slots.Where(s => s.Break.Date <= _input.Until
            && s.Break.Date >= campaign.StartDate && s.Break.Date <= campaign.EndDate))
        {
            var conflict = Conflict(campaign, slot, null);
            var reason = conflict is PlacementReason.Used or PlacementReason.Excluded
                ? conflict
                : StaticReason(campaign, slot) ?? conflict ?? PlacementReason.Full;
            reasons[reason] = reasons.GetValueOrDefault(reason) + 1;
        }

        return reasons;
    }

    /// <summary>La tête et la fin d'écran tournent d'un écran à l'autre et d'un jour à l'autre.</summary>
    private List<PlacedSpot> Placed()
    {
        var placed = new List<PlacedSpot>();
        foreach (var day in _slots.Where(s => s.Break.Date <= _input.Until).GroupBy(s => s.Break.Date))
        {
            var turn = day.Key.DayNumber;
            foreach (var slot in day)
            {
                var entries = slot.Entries.OrderBy(e => e.Need.Campaign.Id).ToList();
                var first = slot.Break.Kept?.Count ?? 0;
                for (var i = 0; i < entries.Count; i++)
                {
                    var entry = entries[(turn + i) % entries.Count];
                    placed.Add(new(slot.Break.TemplateId, slot.Break.Date, first + i, entry.Need.Campaign.Id,
                        entry.Spot.Id, entry.Spot.DurationMs, entry.MakesGoodId));
                }

                turn++;
            }
        }

        return placed;
    }

    private sealed record Entry(Need Need, PlacementSpot Spot, int Number, Guid? MakesGoodId, bool IsManual = false);

    /// <summary>Un passage à la main accepté.</summary>
    private sealed record Seat(Slot Slot, PlacementCampaign Campaign, PlacementSpot Spot, Guid? MakesGoodId);

    /// <summary>Sa part de l'axe des poids : une tranche de poids 3 y tient trois fois plus de place.</summary>
    private sealed record Candidate(Slot Slot, long Start, long End);

    private sealed class Slot(PlacementBreak screen)
    {
        public PlacementBreak Break { get; } = screen;

        public List<Entry> Entries { get; } = [];

        public long RoomMs =>
            Break.SpotRoomMs - (Break.Kept?.Sum(k => (long)k.DurationMs) ?? 0) - Entries.Sum(e => (long)e.Spot.DurationMs);

        public IEnumerable<KeptPlacement> Occupants(Entry? without) =>
            (Break.Kept ?? []).Concat(Entries.Where(e => e != without).Select(e => new KeptPlacement(
                e.Need.Campaign.Id, e.Need.Campaign.AdvertiserId, e.Need.Campaign.Sector, e.Spot.DurationMs)));
    }

    /// <summary>Ce qu'il reste à placer pour une campagne dans l'horizon.</summary>
    private sealed class Need
    {
        private readonly List<PlacementSpot> _rotation;
        private readonly List<MissedAiring> _missed;
        private readonly int _regular;

        /// <param name="campaign">Campagne à placer.</param>
        /// <param name="candidates">Écrans possibles.</param>
        /// <param name="totalWeight">Longueur de l'axe des poids.</param>
        /// <param name="regular">Passages normaux de l'horizon.</param>
        /// <param name="missed">Passages à rattraper, en plus.</param>
        /// <param name="manual">Passages à la main de l'horizon.</param>
        public Need(
            PlacementCampaign campaign, List<Candidate> candidates, long totalWeight, int regular,
            List<MissedAiring> missed, int manual)
        {
            var quota = regular + missed.Count;
            (_regular, _missed, Manual) = (regular, missed, manual);
            Campaign = campaign;
            Candidates = candidates;
            TotalWeight = totalWeight;
            Quota = quota;
            Phase = campaign.Id.ToByteArray()[^1] / 256.0;
            _rotation = Rotation(campaign.Spots);
            // Trois niveaux : au-delà, l'ordre exact des besoins effacerait le retard et la priorité.
            Tightness = quota >= candidates.Count ? 2 : quota * 2 >= candidates.Count ? 1 : 0;
        }

        public PlacementCampaign Campaign { get; }

        public int Manual { get; }

        /// <summary>Écrans possibles de l'horizon, dans l'ordre, placés sur l'axe des poids de tranche.</summary>
        public List<Candidate> Candidates { get; }

        public long TotalWeight { get; }

        public int Quota { get; }

        /// <summary>Décalage propre à la campagne : deux campagnes ne visent pas les mêmes heures.</summary>
        public double Phase { get; }

        public int Tightness { get; }

        public int Placed { get; set; }

        public bool IsStuck { get; set; }

        public int Missing => Quota - Placed;

        /// <summary>Ce que les écrans permettent au mieux : une demande impossible ne donne aucun avantage.</summary>
        public int Goal => Math.Min(Quota, Candidates.Count);

        public int RegularGoal => Math.Min(_regular, Candidates.Count);

        /// <summary>Le manqué à rattraper maintenant. Nul : c'est encore le tour d'un passage normal.</summary>
        public MissedAiring? NextMissed => Placed >= _regular && Placed < Quota ? _missed[Placed - _regular] : null;

        /// <summary>Les passages normaux sont servis d'abord : ce qui manque, ce sont les rattrapages.</summary>
        public IReadOnlyList<Guid> Unreplaced => [.. _missed.TakeLast(Missing).Select(m => m.Id)];

        /// <summary>Retard en dixièmes : à moins d'un dixième d'écart, la priorité décide.</summary>
        public int Lateness => Goal == 0 ? 0 : (int)((((Goal - Placed) * 10L) + Goal - 1) / Goal);

        public IEnumerable<Slot> Nearest(double position)
        {
            int low = 0, high = Candidates.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                (low, high) = Candidates[middle].End <= position ? (middle + 1, high) : (low, middle);
            }

            for (var before = low - 1; before >= 0 || high < Candidates.Count;)
            {
                var takeBefore = high >= Candidates.Count
                    || (before >= 0 && position - Candidates[before].End <= Candidates[high].Start - position);
                yield return Candidates[takeBefore ? before-- : high++].Slot;
            }
        }

        /// <summary>
        /// Écrans pour un rattrapage : même tranche d'abord, puis un rattrapage par jour avant d'en mettre deux, puis
        /// le plus tôt.
        /// </summary>
        public IEnumerable<Slot> ForMissed(MissedAiring missed)
        {
            var windows = Campaign.Windows.Select(w => w.Window)
                .Where(w => w.Covers(missed.Date.DayOfWeek, missed.Time)).ToList();
            var perDay = Candidates.Select(c => c.Slot)
                .Where(s => s.Entries.Any(e => e.Need == this && e.MakesGoodId is not null))
                .GroupBy(s => s.Break.Date).ToDictionary(g => g.Key, g => g.Count());
            // Liste figée : l'appelant modifie les écrans qu'il parcourt.
            return Candidates.Select(c => c.Slot)
                .OrderBy(s => !windows.Any(w => w.Covers(s.Break.Date.DayOfWeek, s.Break.Time)))
                .ThenBy(s => perDay.GetValueOrDefault(s.Break.Date))
                .ThenBy(s => s.Break.DueAt).ThenBy(s => s.Break.TemplateId)
                .ToList();
        }

        /// <summary>La version dont c'est le tour, ou la suivante qui est valable et qui tient.</summary>
        public PlacementSpot? SpotFor(int number, DateOnly date, long roomMs)
        {
            for (var i = 0; i < _rotation.Count; i++)
            {
                var spot = _rotation[(number + i) % _rotation.Count];
                if (spot.DurationMs <= roomMs && spot.IsValidOn(date))
                {
                    return spot;
                }
            }

            return null;
        }

        /// <summary>Un tour de rotation : chaque version selon son poids, aussi alternée que possible.</summary>
        private static List<PlacementSpot> Rotation(IReadOnlyList<PlacementSpot> spots)
        {
            var ordered = spots.OrderBy(s => s.Id).ToList();
            var total = ordered.Sum(s => s.Weight);
            var credit = new int[ordered.Count];
            var turn = new List<PlacementSpot>(total);
            for (var i = 0; i < total; i++)
            {
                var best = 0;
                for (var j = 0; j < ordered.Count; j++)
                {
                    credit[j] += ordered[j].Weight;
                    best = credit[j] > credit[best] ? j : best;
                }

                credit[best] -= total;
                turn.Add(ordered[best]);
            }

            return turn;
        }
    }
}
