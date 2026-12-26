using AzuraPortail.Infrastructure.Jobs;

namespace AzuraPortail.Infrastructure.Audio;

public sealed record BuildPeaksPayload(Guid FileId);

/// <summary>Forme d'onde fine d'un original déposé avant la découpe (CHR-08). Les suivants l'ont dès l'analyse.</summary>
public sealed class BuildPeaks(AudioStorage storage, AudioProbe probe, AudioSlots slots) : IJobHandler
{
    public const string Type = "audio.peaks";

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var fileId = job.ReadPayload<BuildPeaksPayload>().FileId;
        var source = storage.OriginalPath(fileId);
        if (File.Exists(storage.PeaksPath(fileId)) || !File.Exists(source))
        {
            return;
        }

        await slots.Semaphore.WaitAsync(cancellationToken);
        try
        {
            var peaks = await probe.FinePeaksAsync(source, cancellationToken)
                ?? throw new InvalidOperationException("Forme d'onde fine impossible.");
            await storage.WritePeaksAsync(fileId, peaks, cancellationToken);
        }
        finally
        {
            slots.Semaphore.Release();
        }
    }
}
