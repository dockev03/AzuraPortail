using System.Security.Cryptography;
using AzuraPortail.Core;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Audit;
using AzuraPortail.Infrastructure.Branding;
using AzuraPortail.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Shows;

/// <summary>Fiche d'une émission ou d'une chronique : son image. Ses personnes sont des droits.</summary>
public sealed class ShowSheets(PortalDbContext db, AuditLog audit)
{
    public async Task<ImageError?> SetImageAsync(Show show, byte[] file, CancellationToken cancellationToken)
    {
        var (picture, error) = LogoImage.Picture(file);
        if (picture is null)
        {
            return error;
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(picture.Data));
        var image = await db.ShowImages.SingleOrDefaultAsync(i => i.ShowId == show.Id, cancellationToken);
        if (image is null)
        {
            db.ShowImages.Add(new ShowImage
            {
                StationId = show.StationId,
                ShowId = show.Id,
                ContentType = picture.ContentType,
                Data = picture.Data,
                Hash = hash,
            });
        }
        else
        {
            image.ContentType = picture.ContentType;
            image.Data = picture.Data;
            image.Hash = hash;
        }

        audit.Add(show.StationId, AuditActions.ShowUpdated, "show", show.Id, show.Name, after: new { image = hash });
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    public async Task RemoveImageAsync(Show show, CancellationToken cancellationToken)
    {
        if (await db.ShowImages.SingleOrDefaultAsync(i => i.ShowId == show.Id, cancellationToken) is not { } image)
        {
            return;
        }

        db.ShowImages.Remove(image);
        audit.Add(show.StationId, AuditActions.ShowUpdated, "show", show.Id, show.Name, before: new { image = image.Hash });
        await db.SaveChangesAsync(cancellationToken);
    }
}
