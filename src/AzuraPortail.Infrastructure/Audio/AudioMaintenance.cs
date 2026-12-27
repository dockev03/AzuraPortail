using AzuraPortail.Core.Audio;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Audio;

/// <summary>Chaque nuit : efface les envois abandonnés et les copies de la bibliothèque et libère les découpes bloquées.</summary>
public sealed class AudioMaintenance(
    PortalDbContext db,
    AudioStorage storage,
    TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "audio.maintenance";

    public static readonly TimeOnly Time = new(3, 55);

    /// <summary>Garde des formes d'onde et pré-écoutes de la bibliothèque.</summary>
    private static readonly TimeSpan _libraryKept = TimeSpan.FromDays(7);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var limit = timeProvider.GetUtcNow() - AudioRules.UploadExpiry;
        var abandoned = await db.AudioUploads.Where(u => u.UpdatedAt < limit).ToListAsync(cancellationToken);
        foreach (var upload in abandoned)
        {
            storage.Delete(upload.Id);
        }

        db.AudioUploads.RemoveRange(abandoned);
        await db.SaveChangesAsync(cancellationToken);

        // Worker disparu au dernier essai : sans cela, plus aucune découpe de ce son ne serait possible.
        if (!await db.Jobs.AnyAsync(
            j => j.Type == EditAudio.Type && (j.Status == JobStatus.Pending || j.Status == JobStatus.Running),
            cancellationToken))
        {
            await db.AudioAssets.IgnoreQueryFilters().Where(a => a.EditStatus == AudioEditStatus.Rendering)
                .ExecuteUpdateAsync(
                    set => set.SetProperty(a => a.EditStatus, AudioEditStatus.Failed), cancellationToken);
        }

        storage.PurgeLibrary(timeProvider.GetUtcNow() - _libraryKept);
    }
}
