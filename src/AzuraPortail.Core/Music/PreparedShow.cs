using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Schedules;

namespace AzuraPortail.Core.Music;

/// <summary>
/// Émission voice-trackée préparée à l'avance (VT-06) : la liste des titres et des voix d'un créneau « musique »,
/// figée à la préparation, puis diffusée à la place de l'AutoDJ (VT-08).
/// </summary>
public sealed class PreparedShow : StationEntity
{
    /// <summary>Préparation possible jusqu'à ce nombre de jours après aujourd'hui.</summary>
    public const int MaxDaysAhead = 7;

    /// <summary>
    /// La liste ne change plus à partir de ce délai avant le créneau : AzuraCast reçoit ses premiers sons trois
    /// minutes avant l'heure, un changement plus tardif ne passerait pas.
    /// </summary>
    public static readonly TimeSpan Settled = TimeSpan.FromMinutes(5);

    /// <summary>Clé du créneau de la grille, ou de l'exception qui l'ajoute.</summary>
    public required Guid BlockKey { get; init; }

    /// <summary>Date locale où le créneau commence.</summary>
    public required DateOnly Date { get; init; }

    public required DateTimeOffset StartsAt { get; init; }

    public required DateTimeOffset EndsAt { get; init; }

    public required Guid ClockId { get; init; }

    /// <summary>Émission du créneau. Nul : créneau sans émission.</summary>
    public Guid? ShowId { get; init; }

    public required Guid PreparedById { get; init; }

    /// <summary>Augmente à chaque modification : une écriture sur une liste déjà changée est refusée.</summary>
    public int Revision { get; set; }

    /// <summary>Dernier état donné par AzuraCast, voir <see cref="PreparedAirState"/>. Nul : pas encore à l'antenne.</summary>
    public string? AirState { get; set; }

    /// <summary>Pourquoi la liste n'est pas envoyée, voir <see cref="PreparedHold"/>.</summary>
    public string? Hold { get; set; }

    /// <summary>Responsables et préparateur prévenus que l'émission s'est arrêtée ou n'est pas passée en entier.</summary>
    public DateTimeOffset? AlertedAt { get; set; }

    public List<PreparedItem> Items { get; } = [];

    public static bool CanPrepare(DateOnly date, DateTimeOffset startsAt, DateOnly today, DateTimeOffset now) =>
        CanEdit(startsAt, now) && date <= today.AddDays(MaxDaysAhead);

    /// <summary>
    /// La grille porte encore ce créneau « musique », aux mêmes heures. Une autre heure type ne compte pas : la liste
    /// est figée.
    /// </summary>
    public bool IsIn(AiringBlock block) =>
        block.Planned.Kind == ScheduleKind.Music && block.Planned.Key == BlockKey && block.Planned.Date == Date
        && block.StartUtc == StartsAt && block.EndUtc == EndsAt;

    public static bool CanEdit(DateTimeOffset startsAt, DateTimeOffset now) => startsAt > now + Settled;
}

/// <summary>État d'une émission préparée dans AzuraCast (contrat du plugin, <c>health.shows</c>).</summary>
public static class PreparedAirState
{
    public const string Waiting = "waiting";
    public const string Open = "open";

    /// <summary>Arrêtée par un direct, sans reprise.</summary>
    public const string Live = "live";

    /// <summary>Station à redémarrer, ou AutoDJ arrêté.</summary>
    public const string Unavailable = "unavailable";

    public const string Ended = "ended";
}

/// <summary>Raison pour laquelle une liste ne part pas dans le plan. L'AutoDJ remplit alors le créneau.</summary>
public static class PreparedHold
{
    /// <summary>Le créneau n'est plus dans la grille à cette heure.</summary>
    public const string Slot = "slot";

    /// <summary>Plus aucun titre disponible.</summary>
    public const string Empty = "empty";

    /// <summary>Plugin AzuraCast trop ancien pour lire une émission.</summary>
    public const string Plugin = "plugin";
}

/// <summary>Une ligne de la liste : un titre, un emplacement resté vide, ou une voix entre deux titres.</summary>
public sealed class PreparedItem : Entity
{
    public Guid PreparedShowId { get; init; }

    public int Position { get; set; }

    public Guid? TrackId { get; set; }

    public Guid? CategoryId { get; set; }

    /// <summary>Raison d'un emplacement vide à la génération, voir <see cref="ClockGap"/>.</summary>
    public string? Gap { get; set; }

    /// <summary>En plus du créneau, au cas où il serait plus court que prévu.</summary>
    public bool Reserve { get; set; }

    /// <summary>Titre choisi à la main.</summary>
    public bool Manual { get; set; }

    public Guid? SoundId { get; set; }

    public Guid? SoundVersionId { get; set; }

    public string? VoiceTitle { get; set; }

    public int? VoiceMs { get; set; }

    public int? VoiceLeadMs { get; set; }

    public int? NextLeadMs { get; set; }

    public int? MusicDuckDb { get; set; }

    /// <summary>Un titre voisin a changé : le calage a été recalculé, la voix est à réécouter.</summary>
    public bool NeedsListening { get; set; }

    public bool IsVoice => SoundId is not null;

    public VoiceMix? Mix
    {
        get => (VoiceLeadMs, NextLeadMs, MusicDuckDb) is ({ } voice, { } next, { } duck) ? new(voice, next, duck) : null;
        set => (VoiceLeadMs, NextLeadMs, MusicDuckDb) = (value?.VoiceLeadMs, value?.NextLeadMs, value?.MusicDuckDb);
    }

    private (Guid?, Guid?, string?, bool) Content => (TrackId, CategoryId, Gap, Manual);

    /// <summary>Échange ce que deux emplacements de titre contiennent. Les voix restent à leur place.</summary>
    internal void SwapContent(PreparedItem other)
    {
        var mine = Content;
        (TrackId, CategoryId, Gap, Manual) = other.Content;
        (other.TrackId, other.CategoryId, other.Gap, other.Manual) = mine;
    }
}

/// <summary>Règles de la liste, sans la base. La liste est donnée dans l'ordre des positions.</summary>
public static class PreparedList
{
    /// <summary>Cette voix a un titre juste avant elle et juste après.</summary>
    public static bool IsBetweenTitles(IReadOnlyList<PreparedItem> items, Guid voiceId)
    {
        var index = items.TakeWhile(i => i.Id != voiceId).Count();
        return index < items.Count
            && IsTitle(items.ElementAtOrDefault(index - 1)) && IsTitle(items.ElementAtOrDefault(index + 1));
    }

    /// <summary>Titres qui entourent chaque voix.</summary>
    public static Dictionary<Guid, (Guid? Previous, Guid? Next)> Neighbours(IReadOnlyList<PreparedItem> items) =>
        items.Index().Where(e => e.Item.IsVoice).ToDictionary(
            e => e.Item.Id,
            e => (items.ElementAtOrDefault(e.Index - 1)?.TrackId, items.ElementAtOrDefault(e.Index + 1)?.TrackId));

    /// <summary>Déplace un titre d'un rang parmi les titres. Faux : impossible.</summary>
    public static bool Move(IReadOnlyList<PreparedItem> items, Guid itemId, int step)
    {
        var titles = items.Where(i => !i.IsVoice).ToList();
        var index = titles.FindIndex(i => i.Id == itemId);
        var target = index + step;
        if (index < 0 || step is not (-1 or 1) || target < 0 || target >= titles.Count)
        {
            return false;
        }

        titles[index].SwapContent(titles[target]);
        return true;
    }

    public static void Number(IReadOnlyList<PreparedItem> items)
    {
        for (var position = 0; position < items.Count; position++)
        {
            items[position].Position = position;
        }
    }

    /// <summary>
    /// Heure estimée de chaque ligne. Un écran ou une chronique passe après le titre en cours ; une voix superposée
    /// n'ajoute que ce qui dépasse des deux titres.
    /// </summary>
    public static IReadOnlyList<DateTimeOffset> Times(
        IReadOnlyList<PreparedItem> items, DateTimeOffset start, IReadOnlyDictionary<Guid, int> airedMs,
        IEnumerable<Interruption> interruptions)
    {
        var waiting = new Queue<Interruption>(interruptions.OrderBy(i => i.At));
        var at = start;
        var times = new List<DateTimeOffset>(items.Count);
        foreach (var item in items)
        {
            while (!item.IsVoice && waiting.TryPeek(out var next) && next.At <= at)
            {
                at += waiting.Dequeue().Duration;
            }

            times.Add(item.IsVoice ? at.AddMilliseconds(-(item.VoiceLeadMs ?? 0)) : at);
            var length = item.IsVoice
                ? Math.Max(0, (item.VoiceMs ?? 0) - (item.VoiceLeadMs ?? 0) - (item.NextLeadMs ?? 0))
                : item.TrackId is { } id ? airedMs.GetValueOrDefault(id) : 0;
            at = at.AddMilliseconds(length);
        }

        return times;
    }

    private static bool IsTitle(PreparedItem? item) => item is { IsVoice: false, TrackId: not null };
}
