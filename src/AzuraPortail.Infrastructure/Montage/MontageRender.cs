using System.Text.Json;
using AzuraPortail.Core.Audio;
using AzuraPortail.Core.Montage;
using AzuraPortail.Infrastructure.Audio;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Montage;

/// <param name="FileId">
/// Fichier envoyé par le monteur, ou fichier à écrire pour une découpe : le même à chaque tentative.
/// </param>
/// <param name="Edit">Points d'une découpe du brut. Nul : le monteur a envoyé un fichier.</param>
public sealed record MontageRenderPayload(Guid TaskId, Guid FileId, string OriginalName, AudioEdit? Edit);

/// <summary>
/// Prépare un brouillon de rendu : vérifie le fichier envoyé, puis corrige son volume comme pour une découpe, sans
/// toucher aux blancs. Rien n'est retenu : seule l'acceptation change la version du son.
/// </summary>
public sealed class MontageRender(
    PortalDbContext db, AudioStorage storage, AudioProbe probe, AudioSlots slots, TimeProvider timeProvider)
    : IJobHandler
{
    public const string Type = "audio.montage";

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var payload = job.ReadPayload<MontageRenderPayload>();
        var task = await db.MontageTasks.AsNoTracking()
            .SingleOrDefaultAsync(t => t.Id == payload.TaskId, cancellationToken);
        if (task is null || !IsExpected(task, payload))
        {
            // Annulée ou réattribuée entre-temps : le fichier envoyé n'a plus de destinataire.
            Discard(payload, keepRegistered: await IsRegisteredAsync(payload.FileId, cancellationToken));
            return;
        }

        var correctedId = payload.Edit is null ? Guid.CreateVersion7() : payload.FileId;
        try
        {
            await RenderAsync(task, payload, correctedId, cancellationToken);
        }
        catch (Exception) when (job.Attempts >= job.MaxAttempts && !cancellationToken.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            await FailAsync(payload, AudioRejection.AnalysisFailed, cancellationToken);
            storage.DeleteCorrected(correctedId);
            Discard(payload, keepRegistered: false);
            throw;
        }
    }

    private async Task RenderAsync(
        MontageTask task, MontageRenderPayload payload, Guid correctedId, CancellationToken cancellationToken)
    {
        var target = (await db.Stations.AsNoTracking().SingleAsync(s => s.Id == task.StationId, cancellationToken))
            .Loudness;
        var source = await db.AudioVersions.AsNoTracking()
            .SingleAsync(v => v.Id == task.SourceVersionId, cancellationToken);
        var output = storage.CorrectedPath(correctedId);
        (string Format, AudioMeasure Measure, long Size, string Sha256)? sent = null;
        AudioMeasure measure;
        await slots.Semaphore.WaitAsync(cancellationToken);
        try
        {
            var input = storage.SourcePath(source);
            var edit = payload.Edit;
            var clipped = source.IsClipped;
            if (edit is null)
            {
                input = storage.OriginalPath(payload.FileId);
                var analysis = await probe.AnalyzeAsync(
                    input, storage.PreviewPath(payload.FileId), cancellationToken);
                if (analysis.Measure is not { } original)
                {
                    await FailAsync(payload, analysis.Rejection!, cancellationToken);
                    storage.Delete(payload.FileId);
                    return;
                }

                sent = (analysis.Format!, original, new FileInfo(input).Length,
                    await AnalyzeAudio.HashAsync(input, cancellationToken));
                clipped = original.IsClipped;
                edit = new AudioEdit(0, original.DurationMs, [], 0, 0);
            }

            measure = await probe.EditAsync(
                input, edit, target, output, storage.PreviewPath(correctedId), cancellationToken);
            measure = measure with { IsClipped = clipped };
        }
        finally
        {
            slots.Semaphore.Release();
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.MontageTasks.Where(t => t.Id == task.Id).ExecuteUpdateAsync(
            set => set.SetProperty(t => t.UpdatedAt, timeProvider.GetUtcNow()), cancellationToken);
        var current = await db.MontageTasks.SingleAsync(t => t.Id == task.Id, cancellationToken);
        if (!IsExpected(current, payload))
        {
            storage.DeleteCorrected(correctedId);
            Discard(payload, keepRegistered: false);
            return;
        }

        var number = await db.AudioVersions.Where(v => v.AssetId == task.AssetId)
            .MaxAsync(v => v.Number, cancellationToken);
        AudioVersion? raw = null;
        if (sent is { } file)
        {
            raw = new AudioVersion
            {
                AssetId = task.AssetId,
                Number = ++number,
                Origin = AudioOrigin.Montage,
                FileId = payload.FileId,
                OriginalName = payload.OriginalName,
                SizeBytes = file.Size,
                Format = file.Format,
                Sha256 = file.Sha256,
                MontageTaskId = task.Id,
            };
            raw.Apply(file.Measure, target.Lufs);
            db.AudioVersions.Add(raw);
        }

        var version = new AudioVersion
        {
            AssetId = task.AssetId,
            Number = ++number,
            Origin = payload.Edit is null ? AudioOrigin.Correction : AudioOrigin.Edit,
            FileId = correctedId,
            OriginalName = payload.OriginalName,
            SizeBytes = new FileInfo(output).Length,
            Format = "flac",
            Sha256 = await AnalyzeAudio.HashAsync(output, cancellationToken),
            Edits = payload.Edit is null ? null : JsonSerializer.Serialize(payload.Edit, JsonSerializerOptions.Web),
            MontageTaskId = task.Id,
        };
        version.Apply(measure, target.Lufs);
        db.AudioVersions.Add(version);

        var replaced = new[] { current.DraftVersionId, current.DraftFileVersionId };
        current.DraftVersionId = version.Id;
        current.DraftFileVersionId = raw?.Id;
        current.RenderStatus = null;
        current.RenderFileId = null;
        await db.SaveChangesAsync(cancellationToken);
        var erased = await db.AudioVersions.Where(v => replaced.Contains(v.Id) && v.DeliveredAt == null)
            .Select(v => v.FileId).ToListAsync(cancellationToken);
        await db.AudioVersions.Where(v => replaced.Contains(v.Id) && v.DeliveredAt == null)
            .ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        erased.ForEach(storage.DeleteDraft);
    }

    private static bool IsExpected(MontageTask task, MontageRenderPayload payload) =>
        task.RenderStatus == MontageRenderStatus.Processing && task.RenderFileId == payload.FileId;

    private Task FailAsync(MontageRenderPayload payload, string reason, CancellationToken cancellationToken) =>
        db.MontageTasks
            .Where(t => t.Id == payload.TaskId && t.RenderFileId == payload.FileId)
            .ExecuteUpdateAsync(
                set => set.SetProperty(t => t.RenderStatus, MontageRenderStatus.Failed)
                    .SetProperty(t => t.RenderError, reason)
                    .SetProperty(t => t.RenderFileId, (Guid?)null),
                cancellationToken);

    private Task<bool> IsRegisteredAsync(Guid fileId, CancellationToken cancellationToken) =>
        db.AudioVersions.AnyAsync(v => v.FileId == fileId, cancellationToken);

    private void Discard(MontageRenderPayload payload, bool keepRegistered)
    {
        if (keepRegistered)
        {
            return;
        }

        if (payload.Edit is null)
        {
            storage.Delete(payload.FileId);
        }
        else
        {
            storage.DeleteCorrected(payload.FileId);
        }
    }
}
