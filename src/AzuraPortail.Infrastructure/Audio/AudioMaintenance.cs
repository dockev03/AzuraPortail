using System.Globalization;
using AzuraPortail.Core.Access;
using AzuraPortail.Core.Audio;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Audio;

/// <summary>Chaque nuit : efface les envois abandonnés et les copies de la bibliothèque, libère les découpes bloquées et prévient les admins si le disque se remplit.</summary>
public sealed class AudioMaintenance(
    PortalDbContext db,
    AudioStorage storage,
    NotificationService notifications,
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
        await CheckDiskAsync(cancellationToken);
    }

    private async Task CheckDiskAsync(CancellationToken cancellationToken)
    {
        var space = storage.Space();
        var used = 1 - ((double)space.Free / space.Total);
        if (used < AudioRules.DiskAlertRatio)
        {
            return;
        }

        var data = new Dictionary<string, string>
        {
            ["percent"] = ((int)(used * 100)).ToString(CultureInfo.InvariantCulture),
        };
        var admins = await db.Users
            .Where(u => u.IsActive && u.Grants.Any(g => g.Role == Role.Admin))
            .ToListAsync(cancellationToken);
        foreach (var admin in admins)
        {
            await notifications.NotifyAsync(admin, NotificationType.DiskAlmostFull, data, cancellationToken);
        }
    }
}
