using System.Text.Json;
using AzuraPortail.Core.Audio;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Audio;

/// <param name="FileId">Fichier à écrire : le même à chaque tentative, pour ne rien laisser derrière.</param>
public sealed record EditAudioPayload(Guid AssetId, Guid FileId, AudioEdit Edit);

/// <summary>
/// Rend une découpe (CHR-08) en une nouvelle version, sans la retenir (ADR-52) : rien ne change à l'antenne tant que
/// personne ne l'a écoutée puis choisie.
/// </summary>
public sealed class EditAudio(PortalDbContext db, AudioStorage storage, AudioProbe probe, AudioSlots slots)
    : IJobHandler
{
    public const string Type = "audio.edit";

    /// <summary>Quelqu'un attend devant l'écran : mieux vaut un échec visible que cinq essais sur une heure.</summary>
    public const int Attempts = 2;

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var payload = job.ReadPayload<EditAudioPayload>();
        var asset = await db.AudioAssets.SingleOrDefaultAsync(a => a.Id == payload.AssetId, cancellationToken);
        if (asset is not { EditStatus: AudioEditStatus.Rendering }
            || await db.AudioVersions.AnyAsync(v => v.FileId == payload.FileId, cancellationToken))
        {
            return;
        }

        try
        {
            await RenderAsync(asset, payload, cancellationToken);
        }
        catch (Exception) when (job.Attempts >= job.MaxAttempts && !cancellationToken.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            await db.AudioAssets.Where(a => a.Id == asset.Id).ExecuteUpdateAsync(
                set => set.SetProperty(a => a.EditStatus, AudioEditStatus.Failed), cancellationToken);
            storage.DeleteCorrected(payload.FileId);
            throw;
        }
    }

    private async Task RenderAsync(AudioAsset asset, EditAudioPayload payload, CancellationToken cancellationToken)
    {
        var source = await db.AudioVersions.SingleAsync(
            v => v.AssetId == asset.Id && v.Number == 1, cancellationToken);
        var target = (await db.Stations.AsNoTracking().SingleAsync(s => s.Id == asset.StationId, cancellationToken))
            .Loudness;
        var output = storage.CorrectedPath(payload.FileId);
        AudioMeasure measure;
        await slots.Semaphore.WaitAsync(cancellationToken);
        try
        {
            measure = await probe.EditAsync(
                storage.SourcePath(source), payload.Edit, target, output, storage.PreviewPath(payload.FileId),
                cancellationToken);
        }
        finally
        {
            slots.Semaphore.Release();
        }

        var version = new AudioVersion
        {
            AssetId = asset.Id,
            Number = 1 + await db.AudioVersions.Where(v => v.AssetId == asset.Id)
                .MaxAsync(v => v.Number, cancellationToken),
            Origin = AudioOrigin.Edit,
            FileId = payload.FileId,
            OriginalName = source.OriginalName,
            SizeBytes = new FileInfo(output).Length,
            Format = "flac",
            Sha256 = await AnalyzeAudio.HashAsync(output, cancellationToken),
            Edits = JsonSerializer.Serialize(payload.Edit, JsonSerializerOptions.Web),
        };
        version.Apply(measure with { IsClipped = source.IsClipped }, target.Lufs);

        // Une découpe jamais retenue n'a pu servir nulle part : la suivante la remplace.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var replaced = await db.AudioVersions
            .Where(v => v.AssetId == asset.Id && v.Origin == AudioOrigin.Edit && !v.WasRetained
                && v.MontageTaskId == null)
            .Select(v => new { v.Id, v.FileId })
            .ToListAsync(cancellationToken);
        var erased = new List<Guid>();
        foreach (var old in replaced)
        {
            // Choisie entre-temps : elle reste.
            if (await db.AudioVersions.Where(v => v.Id == old.Id && !v.WasRetained)
                .ExecuteDeleteAsync(cancellationToken) == 1)
            {
                erased.Add(old.FileId);
            }
        }

        db.AudioVersions.Add(version);
        asset.EditStatus = null;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        erased.ForEach(storage.DeleteCorrected);
    }
}
