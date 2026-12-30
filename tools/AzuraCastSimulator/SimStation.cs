using System.Globalization;
using System.Text.Json;
using AzuraPortail.Core.Music;
using AzuraPortail.Infrastructure.AzuraCast;

namespace AzuraCastSimulator;

/// <summary>
/// Antenne et plugin simulés. Chaque accès rattrape d'abord le temps écoulé.
/// L'heure stricte suit les constats de l'étape 03b : le titre coupé reprend où il en était.
/// </summary>
public sealed class SimStation
{
    private const int HistoryLimit = 10_000;

    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, Entry> _items = [];
    private readonly Queue<Track> _queue = new();
    private readonly Queue<Track> _strictQueue = new();
    private readonly List<PluginPlay> _plays = [];
    private readonly List<(DateTimeOffset Start, DateTimeOffset End)> _liveHistory = [];
    private Track? _current;
    private Track? _interrupted;
    private DateTimeOffset _idleSince;
    private DateTimeOffset _lastTick;
    private long _historyId;
    private int _rotation;
    private string? _planJson;

    public SimStation(SimClock clock)
    {
        Clock = clock;
        _idleSince = _lastTick = clock.Now;
    }

    public SimClock Clock { get; }

    public SimLibrary Library { get; } = new();

    public long Revision { get; private set; }

    public bool IsLive { get; private set; }

    public string Streamer { get; private set; } = "";

    public DateTimeOffset? LiveSince { get; private set; }

    public int Listeners { get; set; } = 12;

    public SimAudience Audience { get; } = new();

    /// <summary>Réglage AutoCue de la station : annoncé, sans effet sur l'antenne simulée.</summary>
    public bool AutoCue { get; set; }

    public T Read<T>(Func<SimStation, T> read)
    {
        lock (_lock)
        {
            Tick();
            return read(this);
        }
    }

    public void Write(Action<SimStation> write)
    {
        lock (_lock)
        {
            Tick();
            write(this);
            Tick();
        }
    }

    public (SimMedia Media, DateTimeOffset StartedAt)? Current =>
        _current is null ? null : (_current.Media, _current.StartedAt);

    /// <summary>Longueur de la file d'une station AzuraCast par défaut.</summary>
    private const int QueueLength = 3;

    /// <summary>Les prochains titres, sans les retirer de la file : interruption, plan, puis rotation.</summary>
    public PluginQueue Upcoming()
    {
        List<Track> tracks = [.. _strictQueue];
        if (_interrupted is { } interrupted)
        {
            tracks.Add(interrupted);
        }

        tracks.AddRange(_queue);
        var rotation = Library.Rotation;
        for (var next = 0; !IsLive && tracks.Count < QueueLength; next++)
        {
            tracks.Add(new Track(rotation[(_rotation + next) % rotation.Count]));
        }

        var at = _current?.EndsAt ?? Clock.Now;
        var items = new List<PluginQueueItem>();
        foreach (var track in tracks.Take(QueueLength))
        {
            var seconds = track.Seconds ?? track.Media.AiredSeconds;
            items.Add(new(track.Media.Title, track.Media.Artist, at, (int)seconds, track.ItemId));
            at = at.AddSeconds(seconds);
        }

        return new PluginQueue(items);
    }

    public PlayPage Plays(long after, int limit)
    {
        List<PluginPlay> page = [.. _plays.Where(play => play.HistoryId > after).Take(limit)];
        var cursor = page.Count > 0 ? page[^1].HistoryId : after;
        return new PlayPage(cursor.ToString(CultureInfo.InvariantCulture), page);
    }

    public void SetLive(bool live, string streamer)
    {
        if (live && !IsLive)
        {
            // Un direct arrête l'émission préparée, sans reprise.
            if (CurrentShow(Clock.Now) is { } show)
            {
                show.ShowState = PreparedAirState.Live;
            }

            // Le titre coupé finit à la connexion ; le reste de l'élément attend la fin du direct.
            Finish(Clock.Now);
            _interrupted = null;
            LiveSince = Clock.Now;

            // Une intervention coupée ne revient pas : le plugin invalide sa source.
            var others = _queue.Where(track => !track.VoiceTrack).ToList();
            _queue.Clear();
            others.ForEach(_queue.Enqueue);
        }
        else if (!live && IsLive)
        {
            _idleSince = Clock.Now;
            if (CurrentShow(Clock.Now) is { } show)
            {
                show.ShowState = PreparedAirState.Live;
            }

            if (LiveSince is { } began)
            {
                _liveHistory.Add((began, Clock.Now));
            }
            LiveSince = null;
            var kept = _queue.Where(track => track.WindowEnd >= Clock.Now).ToList();
            _queue.Clear();
            kept.ForEach(_queue.Enqueue);
        }

        IsLive = live;
        Streamer = live ? streamer : "";
    }

    public void PutPlan(BroadcastPlan plan)
    {
        if (plan.Version != 1 || plan.From >= plan.To || plan.Items is null)
        {
            throw new SimException(400, "invalid_plan", "Plan mal formé.");
        }

        var json = JsonSerializer.Serialize(plan, JsonSerializerOptions.Web);
        if (_planJson is not null && plan.Revision <= Revision)
        {
            if (plan.Revision == Revision && json == _planJson)
            {
                return;
            }

            throw new SimException(409, AzuraCastErrors.StaleRevision, "Révision périmée.");
        }

        // Tout est contrôlé avant la première modification : l'ancien plan reste actif en cas de refus.
        EnsureKnownMedia(plan.Items);
        foreach (var item in plan.Items)
        {
            EnsureNotModified(item);
        }

        foreach (var id in _items
            .Where(pair => !pair.Value.Started && pair.Value.Item.DueAt >= plan.From && pair.Value.Item.DueAt < plan.To)
            .Select(pair => pair.Key)
            .Except(plan.Items.Select(item => item.Id))
            .ToList())
        {
            _items.Remove(id);
        }

        foreach (var item in plan.Items)
        {
            Store(item);
        }

        Revision = plan.Revision;
        _planJson = json;
    }

    public void PutItem(PlanItem item)
    {
        EnsureKnownMedia([item]);
        EnsureNotModified(item);
        Store(item);
    }

    public void DeleteItem(Guid id)
    {
        if (!_items.TryGetValue(id, out var entry))
        {
            throw new SimException(404, AzuraCastErrors.NotFound, "Élément inconnu.");
        }

        if (entry.Started)
        {
            throw new SimException(409, AzuraCastErrors.ItemStarted, "Élément déjà commencé.");
        }

        _items.Remove(id);
    }

    private void Store(PlanItem item)
    {
        // Inchangé : il garde son état, comme dans le plugin.
        if (!_items.TryGetValue(item.Id, out var entry)
            || (!entry.Started && JsonSerializer.Serialize(entry.Item) != JsonSerializer.Serialize(item)))
        {
            _items[item.Id] = new Entry(item);
        }
    }

    private void EnsureKnownMedia(IReadOnlyList<PlanItem> items)
    {
        if (items.Any(item => item?.Media is null || item.Media.Count == 0))
        {
            throw new SimException(400, "invalid_plan", "Élément sans média.");
        }

        List<string> unknown = [.. items.Where(item => item.Kind != PlanItemKind.Show)
            .SelectMany(item => item.Media).Where(id => Library.Find(id) is null).Distinct()];
        if (unknown.Count > 0)
        {
            throw new SimException(422, AzuraCastErrors.UnknownMedia, "Médias inconnus.", unknown);
        }
    }

    private void EnsureNotModified(PlanItem item)
    {
        if (_items.TryGetValue(item.Id, out var entry) && entry.Started
            && JsonSerializer.Serialize(entry.Item, JsonSerializerOptions.Web)
                != JsonSerializer.Serialize(item, JsonSerializerOptions.Web))
        {
            throw new SimException(409, AzuraCastErrors.ItemStarted, "Élément déjà commencé.");
        }
    }

    private void Tick()
    {
        var now = Clock.Now;
        while (!IsLive)
        {
            if (_current is null)
            {
                Start(Next(_idleSince), _idleSince);
                continue;
            }

            if (NextStrict(now) is var (entry, minute))
            {
                // La suite du titre coupé n'est pas rattachée au plan : une seule preuve par son.
                _interrupted = _current with { ItemId = null, Position = null, Seconds = (_current.EndsAt - minute).TotalSeconds };
                Finish(minute);
                Enqueue(entry, _strictQueue);
                Start(_strictQueue.Dequeue(), minute);
            }
            else if (_current.EndsAt <= now)
            {
                var end = _current.EndsAt;
                Finish(end);
                Start(Next(end), end);
            }
            else
            {
                break;
            }
        }

        _lastTick = now;
    }

    /// <summary>La file d'interruption n'est contrôlée qu'à chaque minute entière.</summary>
    private (Entry Entry, DateTimeOffset Minute)? NextStrict(DateTimeOffset now)
    {
        if (_current is not { Strict: false } current)
        {
            return null;
        }

        return _items.Values
            .Where(entry => !entry.Started && entry.Item.Mode == PlanItemMode.Strict)
            .Select(entry => (Entry: entry, Minute: NextMinute(Latest(entry.Item.DueAt, current.StartedAt, _lastTick))))
            .Where(found => found.Minute <= now
                && found.Minute < current.EndsAt
                && found.Minute < found.Entry.Item.WindowEnd)
            .OrderBy(found => found.Minute)
            .ThenByDescending(found => found.Entry.Item.Priority)
            .Select(found => ((Entry, DateTimeOffset)?)found)
            .FirstOrDefault();
    }

    private Track Next(DateTimeOffset at)
    {
        if (_strictQueue.TryDequeue(out var strict))
        {
            return strict;
        }

        if (_interrupted is { } interrupted)
        {
            _interrupted = null;
            return interrupted;
        }

        var show = CurrentShow(at);
        if (_queue.Count == 0 && show is not null && NextInShow(show, at) is { } sound)
        {
            return sound;
        }

        if (_queue.Count == 0)
        {
            var due = _items.Values
                .Where(entry => !entry.Started && entry.Item.Mode == PlanItemMode.Soft
                    && entry.Item.DueAt <= at && at <= entry.Item.WindowEnd)
                .Where(entry => entry.Item.Kind != PlanItemKind.Show)
                .Where(entry => entry.Item.Kind != PlanItemKind.VoiceTrack
                    || (entry.Item.Media.All(id => Library.Find(id) is not null) && !_liveHistory.Any(live => live.Start <= at && live.End > entry.Item.DueAt)))
                .OrderByDescending(entry => entry.Item.Priority)
                .ThenBy(entry => entry.Item.DueAt)
                .FirstOrDefault();
            if (due is not null)
            {
                Enqueue(due, _queue);
            }
        }

        if (_queue.TryDequeue(out var queued))
        {
            return queued;
        }

        var rotation = Library.Rotation;
        return new Track(rotation[_rotation++ % rotation.Count]);
    }

    /// <summary>États donnés par <c>health</c>.</summary>
    public IReadOnlyList<PluginShow> Shows() =>
    [
        .. _items.Values.Where(entry => entry.Item.Kind == PlanItemKind.Show)
            .Select(entry => new PluginShow(entry.Item.Id, entry.ShowState
                ?? (Clock.Now >= entry.Item.WindowEnd ? PreparedAirState.Ended
                    : entry.Started ? PreparedAirState.Open : PreparedAirState.Waiting))),
    ];

    private Entry? CurrentShow(DateTimeOffset at) => _items.Values.FirstOrDefault(entry =>
        entry.Item.Kind == PlanItemKind.Show && entry.ShowState is null
        && entry.Item.DueAt <= at && at < entry.Item.WindowEnd);

    /// <summary>
    /// Émission préparée : un écran ou une chronique dû passe entre deux titres, sinon le son suivant. Un son absent
    /// d'AzuraCast est sauté, avec la voix qu'il entoure.
    /// </summary>
    private Track? NextInShow(Entry show, DateTimeOffset at)
    {
        var item = show.Item;
        if (item.Breaks is { } breaks)
        {
            // Émission enregistrée : seuls les éléments nommés à cette coupure passent, même en avance.
            var known = Enumerable.Range(show.Next, item.Media.Count - show.Next)
                .FirstOrDefault(p => Library.Find(item.Media[p]) is not null, item.Media.Count);
            foreach (var pause in breaks.Where(b => b.After >= show.Next - 1 && b.After < known && b.NotBefore <= at))
            {
                if (_items.TryGetValue(pause.ItemId, out var planned) && !planned.Started
                    && planned.Item.Mode == PlanItemMode.Soft && at <= planned.Item.WindowEnd)
                {
                    show.Started = true;
                    Enqueue(planned, _queue);
                    return _queue.Dequeue();
                }
            }
        }

        var voices = (item.Voices ?? []).ToDictionary(voice => voice.Position, voice => voice.Mix);
        bool IsKnown(int position) => position < item.Media.Count && Library.Find(item.Media[position]) is not null;
        while (show.Next < item.Media.Count && (!IsKnown(show.Next)
            || (voices.ContainsKey(show.Next) && !(IsKnown(show.Next - 1) && IsKnown(show.Next + 1)))))
        {
            show.Next++;
        }

        if (item.Breaks is null && !voices.ContainsKey(show.Next) && !voices.ContainsKey(show.Next - 1)
            && _items.Values.Where(entry => !entry.Started && entry.Item.Mode == PlanItemMode.Soft
                    && (entry.Item.Kind is PlanItemKind.AdBreak or PlanItemKind.Segment or PlanItemKind.Fallback)
                    && entry.Item.DueAt <= at && at <= entry.Item.WindowEnd)
                .MaxBy(entry => entry.Item.Priority) is { } due)
        {
            Enqueue(due, _queue);
            return _queue.Dequeue();
        }

        if (show.Next >= item.Media.Count)
        {
            show.ShowState = PreparedAirState.Ended;
            return null;
        }

        show.Started = true;
        var position = show.Next++;
        var media = Library.Find(item.Media[position])!;
        var under = voices.TryGetValue(position, out var own) ? own?.NextLeadMs ?? 0
            : voices.GetValueOrDefault(position + 1)?.VoiceLeadMs ?? 0;
        return new Track(media)
        {
            ItemId = item.Id,
            Position = position,
            WindowEnd = item.WindowEnd,
            Seconds = media.AiredSeconds - (under / 1000.0),
        };
    }

    private void Enqueue(Entry entry, Queue<Track> queue)
    {
        entry.Started = true;
        for (var position = 0; position < entry.Item.Media.Count; position++)
        {
            queue.Enqueue(new Track(Library.Find(entry.Item.Media[position])!)
            {
                ItemId = entry.Item.Id,
                Position = position,
                Strict = entry.Item.Mode == PlanItemMode.Strict,
                VoiceTrack = entry.Item.Kind == PlanItemKind.VoiceTrack,
                WindowEnd = entry.Item.WindowEnd,
                Seconds = MixedSeconds(entry.Item, position),
            });
        }
    }

    /// <summary>
    /// Enchaînement superposé (VT-05) : comme AzuraCast, une ligne se ferme au départ de la suivante. Nul : durée du
    /// son, y compris quand le calage ne tient pas dans le premier titre.
    /// </summary>
    private double? MixedSeconds(PlanItem item, int position)
    {
        if (item.Mix is not { } mix || item.Media.Count != 3 || position == 2)
        {
            return null;
        }

        var previous = Library.Find(item.Media[0])!.AiredSeconds;
        var lead = mix.VoiceLeadMs / 1000.0;
        if (lead > previous)
        {
            return null;
        }

        return position == 0
            ? previous - lead
            : Math.Max(lead, Library.Find(item.Media[1])!.AiredSeconds - (mix.NextLeadMs / 1000.0));
    }

    private void Start(Track track, DateTimeOffset at) =>
        _current = track with { StartedAt = at, EndsAt = at.AddSeconds(Math.Max(1, track.Seconds ?? track.Media.AiredSeconds)) };

    private void Finish(DateTimeOffset at)
    {
        // AzuraCast ignore dans l'historique un titre identique au précédent (titre et artiste, pas le fichier).
        var previous = _plays.Count == 0 ? null : Library.Find(_plays[^1].MediaId!);
        if (_current is { } track
            && (previous is null || (previous.Title, previous.Artist) != (track.Media.Title, track.Media.Artist)))
        {
            _plays.Add(new PluginPlay(
                ++_historyId, track.ItemId, track.Position, track.Media.UniqueId,
                track.StartedAt, at, Listeners, Live: false));
            if (_plays.Count > HistoryLimit)
            {
                _plays.RemoveAt(0);
            }
        }

        _current = null;
        _idleSince = at;
    }

    private static DateTimeOffset Latest(DateTimeOffset a, DateTimeOffset b, DateTimeOffset c) =>
        new[] { a, b, c }.Max();

    private static DateTimeOffset NextMinute(DateTimeOffset instant)
    {
        var utc = instant.ToUniversalTime();
        var excess = utc.Ticks % TimeSpan.TicksPerMinute;
        return excess == 0 ? utc : utc.AddTicks(TimeSpan.TicksPerMinute - excess);
    }

    private sealed class Entry(PlanItem item)
    {
        public PlanItem Item { get; } = item;

        public bool Started { get; set; }

        /// <summary>Prochain son d'une émission préparée.</summary>
        public int Next { get; set; }

        /// <summary>Arrêtée ou finie. Nul : déduit de l'heure.</summary>
        public string? ShowState { get; set; }
    }

    private sealed record Track(SimMedia Media)
    {
        public Guid? ItemId { get; init; }

        public int? Position { get; init; }

        public bool Strict { get; init; }

        public bool VoiceTrack { get; init; }

        /// <summary>Durée restante d'un titre coupé ; sinon celle du son.</summary>
        public double? Seconds { get; init; }

        public DateTimeOffset WindowEnd { get; init; }

        public DateTimeOffset StartedAt { get; init; }

        public DateTimeOffset EndsAt { get; init; }
    }
}
