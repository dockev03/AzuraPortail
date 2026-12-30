using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Audit;
using AzuraPortail.Core.Music;
using AzuraPortail.Core.Playout;
using AzuraPortail.Core.Recordings;
using AzuraPortail.Core.Schedules;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Music;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Playout;
using AzuraPortail.Infrastructure.Rundowns;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AzuraPortail.Infrastructure.Recordings;

public static class RecordingErrors
{
    public const string NotFound = "recording_not_found";

    /// <summary>Le créneau a déjà son émission.</summary>
    public const string Exists = "recording_exists";

    public const string Frozen = "recording_frozen";

    /// <summary>La grille ne porte plus ce créneau : seule la suppression reste possible.</summary>
    public const string SlotGone = "recording_slot_gone";

    public const string Invalid = "recording_invalid";

    public const string Forbidden = "forbidden";

    public const string ShowInactive = "show_inactive";
}

/// <summary>Une date d'un créneau « enregistré » avec émission, telle que la grille publiée la porte.</summary>
/// <param name="BlockKey">Clé stable : pour une exception qui remplace un créneau, celle de ce dernier.</param>
public sealed record RecordedSlot(DateOnly Date, Guid BlockKey, Guid ShowId, DateTimeOffset Start, DateTimeOffset End);

/// <param name="RecordingId">Nul : rien n'est encore déposé.</param>
/// <param name="State">Vis-à-vis de l'antenne, voir <see cref="PreparedState"/>.</param>
/// <param name="FromStudio">Reçue d'AntennaLive (PAD-03).</param>
public sealed record RecordingListItem(
    Guid? RecordingId, DateOnly Date, Guid BlockKey, string Show, string? Title, DateTimeOffset Start,
    DateTimeOffset End, string? Status, DateTimeOffset FrozenAt, bool Frozen, bool SlotGone, bool CanWrite,
    string? State, bool FromStudio);

public sealed record RecordingTrackView(int OffsetMs, string Title, string? Artist);

/// <param name="Status">État du son. Nul : le fichier n'est pas arrivé.</param>
/// <param name="ExpectedAt">Heure estimée, écrans compris. Nulle : pas prête, ou elle ne passera pas.</param>
/// <param name="WontAir">Prête, mais le créneau sera fini avant elle.</param>
/// <param name="AirStatus">Preuve d'AzuraCast, voir <see cref="PlayoutItemMedia.Status"/>. Nulle : pas encore jugée.</param>
/// <param name="ReceivedBytes">Envoi interrompu : octets déjà reçus, et <paramref name="SizeBytes"/> attendus.</param>
public sealed record RecordingPartView(
    Guid Id, int Position, bool AdBreakAfter, string? Status, string? Rejection, string? FileName, int? DurationMs,
    Guid? VersionId, IReadOnlyList<AudioVersion> Versions, IReadOnlyList<string> Warnings, long? ReceivedBytes,
    long? SizeBytes, IReadOnlyList<RecordingTrackView> Tracks, DateTimeOffset? ExpectedAt, bool WontAir,
    string? AirStatus, int? PlayedMs);

/// <summary>Écran ou chronique du plan prévu pendant l'émission, sans son titre.</summary>
/// <param name="ExpectedAt">Heure estimée à sa coupure. Nulle : hors de l'émission, à son heure.</param>
/// <param name="After">Rang de la partie qu'il suit. -1 : avant la première.</param>
/// <param name="Unplaced">Aucune coupure assez proche : il ne passe pas pendant l'émission.</param>
/// <param name="AirStatus">Preuve d'AzuraCast ou du studio. Nulle : pas encore jugé.</param>
public sealed record RecordingScreen(
    Guid PlanItemId, DateTimeOffset At, int DurationMs, string Kind, DateTimeOffset? ExpectedAt, int? After, bool Unplaced,
    string? AirStatus);

public sealed record RecordingDetail(
    Guid Id, DateOnly Date, Guid BlockKey, string Show, string Title, DateTimeOffset Start, DateTimeOffset End,
    string Status, IReadOnlyList<string> Problems, DateTimeOffset FrozenAt, bool Frozen, bool CanWrite,
    int PartsMs, IReadOnlyList<RecordingPartView> Parts, IReadOnlyList<RecordingScreen> Screens,
    string State, bool FromStudio);

public sealed record RecordingTrackInput(int OffsetMs, string Title, string? Artist = null);

/// <summary>
/// Dépôt d'une émission enregistrée (PAD-01, PAD-02). Sans validation (QO-16). <see cref="SendRecordings"/>
/// l'envoie à l'antenne.
/// Tous les droits sont contrôlés ici : ceux de l'émission du créneau.
/// </summary>
public sealed class RecordingService(
    PortalDbContext db, RundownService rundowns, RecordingScreens screens, PlayoutPlan plan, AudioStorage storage,
    AuditLog audit, TimeProvider time)
{
    private const string Entity = "recording";

    public static bool CanWrite(EffectiveRights rights, Guid showId) =>
        rights.Allows(PortalAction.SubmitSegments, AccessLevel.Write, showId);

    public static bool CanRead(EffectiveRights rights, Guid showId) =>
        CanWrite(rights, showId) || rights.Allows(PortalAction.ViewOthersSegments, AccessLevel.Write, showId);

    /// <summary>Les créneaux « enregistré » d'hier à 13 jours.</summary>
    public async Task<IReadOnlyList<RecordedSlot>> SlotsAsync(CancellationToken cancellationToken)
    {
        if (await db.FirstStationIdAsync(cancellationToken) is null)
        {
            return [];
        }

        var slots = new List<RecordedSlot>();
        foreach (var slot in await rundowns.SlotsAsync(cancellationToken))
        {
            if (slot is { Orphan: false, Kind: ScheduleKind.Recorded })
            {
                slots.Add(new(
                    slot.Date, await rundowns.SlotKeyAsync(slot.Date, slot.BlockKey, cancellationToken), slot.ShowId,
                    slot.Start, slot.End));
            }
        }

        return slots;
    }

    public Task<IReadOnlyList<RecordingListItem>> ListAsync(
        EffectiveRights rights, CancellationToken cancellationToken) =>
        ListAsync(show => CanRead(rights, show), show => CanWrite(rights, show), cancellationToken);

    /// <summary>Sans contrôle de droits : <see cref="StudioRecordings"/> s'en sert pour un appareil associé.</summary>
    internal async Task<IReadOnlyList<RecordingListItem>> ListAsync(
        Func<Guid, bool> canRead, Func<Guid, bool> canWrite, CancellationToken cancellationToken)
    {
        var slots = await SlotsAsync(cancellationToken);
        if (slots.Count == 0 && !await db.Recordings.AnyAsync(cancellationToken))
        {
            return [];
        }

        var clock = await ClockAsync(cancellationToken);
        var now = time.GetUtcNow();
        var first = clock.Today.AddDays(-1);
        var recordings = await db.Recordings.AsNoTracking().Include(r => r.Parts).Where(r => r.Date >= first)
            .ToListAsync(cancellationToken);
        var statuses = await StatusesAsync(recordings.SelectMany(r => r.Parts), cancellationToken);
        var shows = await db.Shows.IgnoreQueryFilters().AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Name, cancellationToken);
        var recordingIds = recordings.Select(r => (Guid?)r.Id).ToList();
        var sent = await db.PlayoutItems.AsNoTracking()
            .Where(i => recordingIds.Contains(i.RecordingId) && i.Status != PlayoutStatus.Cancelled)
            .ToDictionaryAsync(i => i.RecordingId!.Value, cancellationToken);
        var list = new List<RecordingListItem>();
        var matched = new HashSet<Guid>();
        foreach (var slot in slots.Where(s => canRead(s.ShowId)))
        {
            var recording = recordings.Find(r => Matches(r, slot));
            if (recording is not null)
            {
                matched.Add(recording.Id);
            }

            list.Add(Item(recording, slot.Date, slot.BlockKey, slot.ShowId, slot.Start, slot.End, false));
        }

        list.AddRange(recordings.Where(r => !matched.Contains(r.Id) && canRead(r.ShowId)).Select(r => Item(
            r, r.Date, r.BlockKey, r.ShowId, r.StartsAt, r.StartsAt.AddMinutes(r.DurationMinutes), true)));
        return [.. list.OrderBy(i => i.Start)];

        RecordingListItem Item(
            Recording? recording, DateOnly date, Guid blockKey, Guid showId, DateTimeOffset start, DateTimeOffset end,
            bool gone) => new(
                recording?.Id, date, blockKey, shows.GetValueOrDefault(showId, string.Empty), recording?.Title,
                clock.ToLocal(start), clock.ToLocal(end),
                recording is null ? null : Status(recording, statuses),
                clock.ToLocal(RecordingRules.FrozenAt(start)), RecordingRules.IsFrozen(start, now), gone,
                canWrite(showId),
                recording is null ? null : PreparedState.Of(
                    recording.Hold, recording.AirState, start, sent.GetValueOrDefault(recording.Id), now),
                recording?.DeclaredHash is not null);
    }

    public async Task<(string? Error, Guid Id)> CreateAsync(
        EffectiveRights rights, DateOnly date, Guid blockKey, string? title, CancellationToken cancellationToken)
    {
        var slot = (await SlotsAsync(cancellationToken))
            .FirstOrDefault(s => s.Date == date && s.BlockKey == blockKey);
        if (slot is null || !CanRead(rights, slot.ShowId))
        {
            return (RecordingErrors.NotFound, default);
        }

        if (!CanWrite(rights, slot.ShowId))
        {
            return (RecordingErrors.Forbidden, default);
        }

        var show = await db.Shows.AsNoTracking().SingleOrDefaultAsync(s => s.Id == slot.ShowId, cancellationToken);
        if (show is not { IsActive: true })
        {
            return (RecordingErrors.ShowInactive, default);
        }

        if (RecordingRules.IsFrozen(slot.Start, time.GetUtcNow()))
        {
            return (RecordingErrors.Frozen, default);
        }

        if (!TryTitle(title, show.Name, out var name))
        {
            return (RecordingErrors.Invalid, default);
        }

        if (await db.Recordings.AnyAsync(r => r.Date == date && r.BlockKey == blockKey, cancellationToken))
        {
            return (RecordingErrors.Exists, default);
        }

        var recording = new Recording
        {
            StationId = show.StationId,
            ShowId = show.Id,
            Date = date,
            BlockKey = blockKey,
            Title = name,
            StartsAt = slot.Start.ToUniversalTime(),
            DurationMinutes = (int)(slot.End - slot.Start).TotalMinutes,
        };
        db.Recordings.Add(recording);
        audit.Add(recording.StationId, AuditActions.RecordingCreated, Entity, recording.Id, name,
            after: new { recording.ShowId, recording.Date, recording.StartsAt });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException
        {
            SqlState: Npgsql.PostgresErrorCodes.UniqueViolation,
        })
        {
            return (RecordingErrors.Exists, default);
        }

        return (null, recording.Id);
    }

    public async Task<RecordingDetail?> GetAsync(EffectiveRights rights, Guid id, CancellationToken cancellationToken)
    {
        var recording = await db.Recordings.AsNoTracking().Include(r => r.Parts).ThenInclude(p => p.Tracks)
            .AsSplitQuery().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        return recording is not null && CanRead(rights, recording.ShowId)
            ? await DetailAsync(recording, CanWrite(rights, recording.ShowId), cancellationToken)
            : null;
    }

    /// <param name="recording">Avec ses parties et leurs titres.</param>
    internal async Task<RecordingDetail> DetailAsync(
        Recording recording, bool canWrite, CancellationToken cancellationToken)
    {
        var id = recording.Id;
        var slot = await SlotOfAsync(recording, cancellationToken);
        var clock = await ClockAsync(cancellationToken);
        var start = slot?.Start ?? recording.StartsAt;
        var end = slot?.End ?? recording.StartsAt.AddMinutes(recording.DurationMinutes);
        var ids = recording.Parts.Select(p => p.AudioAssetId).OfType<Guid>().ToList();
        var assets = await db.AudioAssets.AsNoTracking().Where(a => ids.Contains(a.Id))
            .Include(a => a.Versions.OrderBy(v => v.Number))
            .ToDictionaryAsync(a => a.Id, cancellationToken);
        var partIds = recording.Parts.Select(p => (Guid?)p.Id).ToList();
        var uploads = await db.AudioUploads.AsNoTracking().Where(u => partIds.Contains(u.RecordingPartId))
            .OrderBy(u => u.UpdatedAt).ToListAsync(cancellationToken);
        var item = await db.PlayoutItems.AsNoTracking().Include(i => i.Media).SingleOrDefaultAsync(
            i => i.RecordingId == id && i.Status != PlayoutStatus.Cancelled, cancellationToken);
        var now = time.GetUtcNow();
        var ready = recording.Parts.OrderBy(p => p.Position)
            .Where(p => p.AudioAssetId is { } a && assets.GetValueOrDefault(a) is { Status: AudioStatus.Ready, DurationMs: not null })
            .ToList();
        var (from, to) = (start.ToUniversalTime(), end.ToUniversalTime());
        var isGone = slot is null && item is null;
        var (airing, due) = isGone ? (null, [])
            : await screens.PlanAsync(
                recording.StationId,
                [.. ready.Select(p => new AiringPart(
                    TimeSpan.FromMilliseconds(assets[p.AudioAssetId!.Value].DurationMs!.Value), p.AdBreakAfter))],
                from, to, clock, cancellationToken);
        if (item is { Airing: { } settled } && !PreparedShow.CanEdit(from, now))
        {
            // Parti : ce qui a été envoyé fait foi, pas ce que le plan donnerait maintenant.
            airing = settled;
            ready = [.. item.Media.OrderBy(m => m.Position)
                .Select(m => recording.Parts.Find(p => p.Id == m.RecordingPartId)).OfType<RecordingPart>()];
        }

        var parts = recording.Parts.OrderBy(p => p.Position).Select(part =>
        {
            var rank = ready.IndexOf(part);
            var expectedAt = rank >= 0 ? airing?.PartsAt.ElementAtOrDefault(rank) : null;
            var proof = item?.Media.Find(m => m.RecordingPartId == part.Id);
            var asset = part.AudioAssetId is { } assetId ? assets.GetValueOrDefault(assetId) : null;
            var current = asset?.Versions.Find(v => v.Id == asset.CurrentVersionId);
            var upload = uploads.LastOrDefault(u => u.RecordingPartId == part.Id);
            var trimmed = Trimmed(asset);
            return new RecordingPartView(
                part.Id, part.Position, part.AdBreakAfter, asset?.Status, asset?.Rejection,
                upload?.FileName ?? asset?.Versions.FirstOrDefault()?.OriginalName, asset?.DurationMs,
                asset?.CurrentVersionId, asset?.Versions ?? [],
                asset?.Status == AudioStatus.Ready && current is not null
                    ? AudioCorrection.Warnings(current, null) : [],
                upload?.ReceivedBytes, upload?.SizeBytes,
                [.. part.Tracks.OrderBy(t => t.OffsetMs)
                    .Select(t => new RecordingTrackView(Math.Max(0, t.OffsetMs - trimmed), t.Title, t.Artist))],
                expectedAt is { } at ? clock.ToLocal(at) : null, rank >= 0 && airing is not null && expectedAt is null,
                proof?.Status, proof?.PlayedMs);
        }).ToList();

        var status = RecordingRules.Status(
            [.. recording.Parts.Select(p => p.AudioAssetId is { } a ? assets.GetValueOrDefault(a)?.Status : null)]);
        var partsMs = parts.Sum(p => p.DurationMs ?? 0);
        List<string> problems = slot is null ? [RecordingProblem.SlotGone] : [];
        if (slot is not null && status == RecordingStatus.Ready
            && RecordingRules.Duration(
                partsMs, due.Where(s => Break(s) is not null).Sum(s => (long)s.Duration.TotalMilliseconds), end - start)
                is { } duration)
        {
            problems.Add(duration);
        }

        if (parts.Exists(p => p.WontAir))
        {
            problems.Add(RecordingProblem.PartsCut);
        }

        if (ready.Count > 0 && due.Any(s => airing!.Unplaced.Contains(s.Id)))
        {
            problems.Add(RecordingProblem.ScreenUnplaced);
        }

        AiringBreak? Break(PlayoutItem screen) => airing?.Breaks.FirstOrDefault(b => b.ItemId == screen.Id);

        var show = await db.Shows.IgnoreQueryFilters().Where(s => s.Id == recording.ShowId).Select(s => s.Name)
            .SingleAsync(cancellationToken);
        return new(
            recording.Id, recording.Date, recording.BlockKey, show, recording.Title, clock.ToLocal(start),
            clock.ToLocal(end), status, problems, clock.ToLocal(RecordingRules.FrozenAt(start)),
            RecordingRules.IsFrozen(start, now), canWrite, partsMs, parts,
            [.. due.Select(s => new RecordingScreen(
                s.Id, clock.ToLocal(s.DueAt), (int)s.Duration.TotalMilliseconds, s.Source,
                Break(s) is { } at ? clock.ToLocal(at.At) : null,
                Break(s) is { } spot ? (spot.After < 0 ? -1 : ready[spot.After].Position) : null,
                airing?.Unplaced.Contains(s.Id) == true,
                s.Status is PlayoutStatus.Planned or PlayoutStatus.Synced ? null : s.Status))],
            PreparedState.Of(recording.Hold, recording.AirState, from, item, now), recording.DeclaredHash is not null);
    }

    public Task<string?> RenameAsync(
        EffectiveRights rights, Guid id, string? title, CancellationToken cancellationToken) =>
        ChangeAsync(rights, id, recording =>
        {
            if (string.IsNullOrWhiteSpace(title) || !TryTitle(title, string.Empty, out var name))
            {
                return Done(RecordingErrors.Invalid);
            }

            audit.Add(recording.StationId, AuditActions.RecordingUpdated, Entity, recording.Id, name,
                new { recording.Title }, new { Title = name });
            recording.Title = name;
            return Done(null);
        }, cancellationToken);

    public async Task<string?> DeleteAsync(EffectiveRights rights, Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await db.FirstStationIdAsync(cancellationToken) is not { } stationId)
        {
            return RecordingErrors.NotFound;
        }

        // Le plan d'abord, comme l'envoi à l'antenne : l'ordre inverse les bloquerait l'un l'autre.
        await using var scope = await PlayoutLock.TakeAsync(db, stationId, cancellationToken);
        var (error, recording) = await LockedAsync(rights, id, allowGone: true, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        (error, var files) = await RemoveAsync(recording!, cancellationToken);
        if (error is null)
        {
            await CommitAsync(transaction, files, cancellationToken);
        }

        return error;
    }

    /// <summary>
    /// Retire du plan puis supprime une émission verrouillée, sans enregistrer. Le verrou du plan est déjà pris. Rend
    /// les fichiers à effacer après coup.
    /// </summary>
    internal async Task<(string? Error, List<Guid> Files)> RemoveAsync(
        Recording recording, CancellationToken cancellationToken)
    {
        var sent = await db.PlayoutItems.AsNoTracking()
            .Where(i => i.RecordingId == recording.Id && (i.Status == PlayoutStatus.Planned || i.Status == PlayoutStatus.Synced))
            .Select(i => (Guid?)i.Id).SingleOrDefaultAsync(cancellationToken);
        if (sent is { } itemId)
        {
            try
            {
                await plan.CancelAsync(recording.StationId, itemId, cancellationToken);
            }
            catch (PlayoutException exception)
            {
                return (exception.Code == PlayoutErrors.AlreadyStarted ? RecordingErrors.Frozen : exception.Code, []);
            }
        }

        var files = await DiscardAsync(recording.Parts, cancellationToken);
        db.Recordings.Remove(recording);
        audit.Add(recording.StationId, AuditActions.RecordingDeleted, Entity, recording.Id, recording.Title,
            before: new { recording.ShowId, recording.Date, Parts = recording.Parts.Count });
        return (null, files);
    }

    public async Task<(string? Error, Guid Id)> AddPartAsync(
        EffectiveRights rights, Guid id, CancellationToken cancellationToken)
    {
        var added = Guid.Empty;
        var error = await ChangeAsync(rights, id, recording =>
        {
            if (recording.Parts.Count >= RecordingRules.MaxParts)
            {
                return Done(RecordingErrors.Invalid);
            }

            var part = new RecordingPart
            {
                StationId = recording.StationId,
                RecordingId = recording.Id,
                Position = recording.Parts.Count,
            };
            // Ajout explicite : l'identifiant est déjà rempli, EF croirait la ligne existante.
            db.RecordingParts.Add(part);
            added = part.Id;
            Changed(recording, new { AddedPart = part.Position + 1 });
            return Done(null);
        }, cancellationToken);
        return (error, added);
    }

    public Task<string?> SetAdBreakAsync(
        EffectiveRights rights, Guid id, Guid partId, bool adBreakAfter, CancellationToken cancellationToken) =>
        ChangeAsync(rights, id, recording =>
        {
            if (recording.Parts.Find(p => p.Id == partId) is not { } part)
            {
                return Done(RecordingErrors.NotFound);
            }

            part.AdBreakAfter = adBreakAfter;
            Changed(recording, new { Part = part.Position + 1, AdBreakAfter = adBreakAfter });
            return Done(null);
        }, cancellationToken);

    /// <summary>La nouvelle liste doit nommer chaque partie une fois.</summary>
    public Task<string?> ReorderAsync(
        EffectiveRights rights, Guid id, IReadOnlyList<Guid>? partIds, CancellationToken cancellationToken) =>
        ChangeAsync(rights, id, recording =>
        {
            if (partIds is null || partIds.Count != recording.Parts.Count
                || !recording.Parts.Select(p => p.Id).ToHashSet().SetEquals(partIds))
            {
                return Done(RecordingErrors.Invalid);
            }

            foreach (var part in recording.Parts)
            {
                part.Position = partIds.ToList().IndexOf(part.Id);
            }

            Changed(recording, new { Order = partIds });
            return Done(null);
        }, cancellationToken);

    public async Task<string?> RemovePartAsync(
        EffectiveRights rights, Guid id, Guid partId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var (error, recording) = await LockedAsync(rights, id, allowGone: false, cancellationToken);
        if (error is not null)
        {
            return error;
        }

        if (recording!.Parts.Find(p => p.Id == partId) is not { } part)
        {
            return RecordingErrors.NotFound;
        }

        var files = await DiscardAsync([part], cancellationToken);
        recording.Parts.Remove(part);
        db.RecordingParts.Remove(part);
        var position = 0;
        foreach (var other in recording.Parts.OrderBy(p => p.Position))
        {
            other.Position = position++;
        }

        Changed(recording, new { RemovedPart = part.Position + 1 });
        await CommitAsync(transaction, files, cancellationToken);
        return null;
    }

    /// <param name="tracks">Heures mesurées sur la version écoutée, celle qui est retenue.</param>
    public Task<string?> SetTracksAsync(
        EffectiveRights rights, Guid id, Guid partId, IReadOnlyList<RecordingTrackInput>? tracks,
        CancellationToken cancellationToken) =>
        ChangeAsync(rights, id, async recording =>
        {
            if (recording.Parts.Find(p => p.Id == partId) is not { } part)
            {
                return RecordingErrors.NotFound;
            }

            var asset = part.AudioAssetId is { } assetId
                ? await db.AudioAssets.Include(a => a.Versions)
                    .SingleOrDefaultAsync(a => a.Id == assetId, cancellationToken)
                : null;
            if (tracks is null || tracks.Count > RecordingRules.MaxTracks
                || tracks.Any(t => t is null || string.IsNullOrWhiteSpace(t.Title)
                    || t.Title.Trim().Length > RecordingRules.MaxTitleLength
                    || t.Artist?.Trim().Length > RecordingRules.MaxTitleLength
                    || t.OffsetMs < 0 || t.OffsetMs >= (asset?.DurationMs ?? (int)AudioRules.MaxDuration.TotalMilliseconds)))
            {
                return RecordingErrors.Invalid;
            }

            var trimmed = Trimmed(asset);

            // Durée et ISRC viennent du studio : un titre resté le même les garde.
            var measured = (await db.RecordingTracks.AsNoTracking().Where(t => t.PartId == part.Id)
                .OrderBy(t => t.OffsetMs).ToListAsync(cancellationToken))
                .ToLookup(t => (t.Title, t.Artist));
            await db.RecordingTracks.Where(t => t.PartId == part.Id).ExecuteDeleteAsync(cancellationToken);
            db.RecordingTracks.AddRange(tracks.Select(t =>
            {
                var (offset, name) = (t.OffsetMs + trimmed, t.Title.Trim());
                var artist = string.IsNullOrWhiteSpace(t.Artist) ? null : t.Artist.Trim();
                var known = measured[(name, artist)].MinBy(m => Math.Abs(m.OffsetMs - offset));
                return new RecordingTrack
                {
                    PartId = part.Id,
                    OffsetMs = offset,
                    Title = name,
                    Artist = artist,
                    DurationMs = known?.DurationMs,
                    Isrc = known?.Isrc,
                };
            }));
            Changed(recording, new { Part = part.Position + 1, Tracks = tracks.Count });
            return null;
        }, cancellationToken);

    /// <summary>Avant ou après correction : l'original reste disponible (CHR-06).</summary>
    public Task<string?> ChooseVersionAsync(
        EffectiveRights rights, Guid id, Guid partId, Guid versionId, CancellationToken cancellationToken) =>
        ChangeAsync(rights, id, async recording =>
        {
            var part = recording.Parts.Find(p => p.Id == partId);
            var asset = part?.AudioAssetId is { } assetId
                ? await db.AudioAssets.Include(a => a.Versions)
                    .SingleOrDefaultAsync(a => a.Id == assetId, cancellationToken)
                : null;
            if (asset is not { Status: AudioStatus.Ready } || asset.Versions.Find(v => v.Id == versionId) is not { } chosen)
            {
                return RecordingErrors.NotFound;
            }

            asset.Retain(chosen);
            audit.Add(asset.StationId, AuditActions.AudioVersionChosen, "audio", asset.Id, asset.Title,
                after: new { chosen.Number, chosen.Origin });
            return null;
        }, cancellationToken);

    /// <summary>Fichier de pré-écoute d'une partie. Nul : rien à écouter, ou pas le droit.</summary>
    public async Task<Guid?> PreviewFileAsync(
        EffectiveRights rights, Guid id, Guid partId, Guid? versionId, CancellationToken cancellationToken)
    {
        var recording = await db.Recordings.AsNoTracking().Include(r => r.Parts)
            .SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (recording is null || !CanRead(rights, recording.ShowId)
            || recording.Parts.Find(p => p.Id == partId)?.AudioAssetId is not { } assetId
            || await db.AudioAssets.AsNoTracking().SingleOrDefaultAsync(a => a.Id == assetId, cancellationToken)
                is not { Status: AudioStatus.Ready } asset)
        {
            return null;
        }

        var wanted = versionId ?? asset.CurrentVersionId;
        return await db.AudioVersions.Where(v => v.AssetId == asset.Id && v.Id == wanted)
            .Select(v => (Guid?)v.FileId).SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>L'envoi d'un fichier sur cette partie est-il permis maintenant ?</summary>
    public async Task<(string? Error, Guid StationId)> CanUploadAsync(
        EffectiveRights rights, Guid partId, CancellationToken cancellationToken)
    {
        var recording = await db.Recordings.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Parts.Any(p => p.Id == partId), cancellationToken);
        if (recording is null || !CanRead(rights, recording.ShowId))
        {
            return (RecordingErrors.NotFound, default);
        }

        return (await RefusalAsync(rights, recording, allowGone: false, cancellationToken), recording.StationId);
    }

    /// <summary>
    /// Rattache le son reçu à sa partie, dans la transaction de fin d'envoi. Le son qu'il remplace part à la
    /// corbeille. Faux : la partie a disparu ou l'émission vient de se figer.
    /// </summary>
    public async Task<bool> AttachAsync(
        EffectiveRights rights, Guid partId, AudioAsset asset, CancellationToken cancellationToken)
    {
        var id = await db.RecordingParts.Where(p => p.Id == partId).Select(p => (Guid?)p.RecordingId)
            .SingleOrDefaultAsync(cancellationToken);
        if (id is null)
        {
            return false;
        }

        var (error, recording) = await LockedAsync(rights, id.Value, allowGone: false, cancellationToken);
        if (error is not null || recording!.Parts.Find(p => p.Id == partId) is not { } part)
        {
            return false;
        }

        await AttachAsync(recording, part, asset, cancellationToken);
        return true;
    }

    /// <summary>Même chose sur une émission déjà verrouillée et contrôlée.</summary>
    internal async Task AttachAsync(
        Recording recording, RecordingPart part, AudioAsset asset, CancellationToken cancellationToken)
    {
        if (part.AudioAssetId is { } previous
            && await db.AudioAssets.SingleOrDefaultAsync(a => a.Id == previous, cancellationToken) is { } old)
        {
            old.DeletedAt = time.GetUtcNow();
        }

        part.AudioAssetId = asset.Id;
        Changed(recording, new { Part = part.Position + 1, Sound = asset.Title });
    }

    public static string Status(Recording recording, IReadOnlyDictionary<Guid, string> sounds) =>
        RecordingRules.Status(
            [.. recording.Parts.Select(p => p.AudioAssetId is { } id ? sounds.GetValueOrDefault(id) : null)]);

    public async Task<Dictionary<Guid, string>> StatusesAsync(
        IEnumerable<RecordingPart> parts, CancellationToken cancellationToken)
    {
        var ids = parts.Select(p => p.AudioAssetId).OfType<Guid>().ToList();
        return await db.AudioAssets.AsNoTracking().Where(a => ids.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Status, cancellationToken);
    }

    public static bool Matches(Recording recording, RecordedSlot slot) =>
        recording.Date == slot.Date && recording.BlockKey == slot.BlockKey && recording.ShowId == slot.ShowId;

    private static int Trimmed(AudioAsset? asset) =>
        asset?.Versions.Find(v => v.Id == asset.CurrentVersionId) is { } current
            ? RecordingRules.TrimmedStartMs(
                current.Origin, asset.Versions.MinBy(v => v.Number)!.LeadingSilenceMs)
            : 0;

    private static Task<string?> Done(string? error) => Task.FromResult(error);

    internal static bool TryTitle(string? title, string fallback, out string name)
    {
        name = string.IsNullOrWhiteSpace(title) ? fallback : title.Trim();
        return name.Length <= RecordingRules.MaxTitleLength && !name.Any(char.IsControl);
    }

    internal void Changed(Recording recording, object after) => audit.Add(
        recording.StationId, AuditActions.RecordingUpdated, Entity, recording.Id, recording.Title, after: after);

    private async Task<string?> ChangeAsync(
        EffectiveRights rights, Guid id, Func<Recording, Task<string?>> change, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var (error, recording) = await LockedAsync(rights, id, allowGone: false, cancellationToken);
        error ??= await change(recording!);
        if (error is null)
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return error;
    }

    /// <summary>Verrouille l'émission : les écritures passent l'une après l'autre.</summary>
    private async Task<(string? Error, Recording? Recording)> LockedAsync(
        EffectiveRights rights, Guid id, bool allowGone, CancellationToken cancellationToken)
    {
        var recording = await LockAsync(id, cancellationToken);
        if (recording is null || !CanRead(rights, recording.ShowId))
        {
            return (RecordingErrors.NotFound, null);
        }

        return (await RefusalAsync(rights, recording, allowGone, cancellationToken), recording);
    }

    /// <summary>Attend les autres écritures de l'émission, jusqu'à la fin de la transaction en cours.</summary>
    internal async Task<Recording?> LockAsync(Guid id, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM recording WHERE id = {id} FOR UPDATE", cancellationToken);
        return await db.Recordings.Include(r => r.Parts).SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    private async Task<string?> RefusalAsync(
        EffectiveRights rights, Recording recording, bool allowGone, CancellationToken cancellationToken) =>
        CanWrite(rights, recording.ShowId)
            ? await ClosedAsync(recording, allowGone, cancellationToken)
            : RecordingErrors.Forbidden;

    /// <summary>Émission figée, ou créneau parti de la grille. Nul : elle peut encore changer.</summary>
    internal async Task<string?> ClosedAsync(
        Recording recording, bool allowGone, CancellationToken cancellationToken)
    {
        var slot = await SlotOfAsync(recording, cancellationToken);
        return RecordingRules.IsFrozen(slot?.Start ?? recording.StartsAt, time.GetUtcNow()) ? RecordingErrors.Frozen
            : slot is null && !allowGone ? RecordingErrors.SlotGone
            : null;
    }

    private async Task<RecordedSlot?> SlotOfAsync(Recording recording, CancellationToken cancellationToken) =>
        (await SlotsAsync(cancellationToken)).FirstOrDefault(s => Matches(recording, s));

    /// <summary>Met les sons à la corbeille. Rend les fichiers des envois inachevés, à effacer après coup.</summary>
    internal async Task<List<Guid>> DiscardAsync(
        IReadOnlyCollection<RecordingPart> parts, CancellationToken cancellationToken)
    {
        var assetIds = parts.Select(p => p.AudioAssetId).OfType<Guid>().ToList();
        foreach (var asset in await db.AudioAssets.Where(a => assetIds.Contains(a.Id))
            .ToListAsync(cancellationToken))
        {
            asset.DeletedAt = time.GetUtcNow();
        }

        var partIds = parts.Select(p => (Guid?)p.Id).ToList();
        var uploads = await db.AudioUploads.Where(u => partIds.Contains(u.RecordingPartId))
            .ToListAsync(cancellationToken);
        db.AudioUploads.RemoveRange(uploads);
        return [.. uploads.Select(u => u.Id)];
    }

    internal async Task CommitAsync(
        IDbContextTransaction transaction, List<Guid> files, CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        files.ForEach(storage.Delete);
    }

    private async Task<StationClock> ClockAsync(CancellationToken cancellationToken) => StationClock.TryCreate(
        await db.Stations.OrderBy(s => s.CreatedAt).Select(s => s.TimeZone).FirstAsync(cancellationToken), time)!;
}
