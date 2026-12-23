using System.Globalization;
using AzuraPortail.Core.Accounts;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Mail;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.Accounts;

/// <summary>Envoie à la personne son lien à usage unique. L'admin le voit aussi, si l'envoi échoue.</summary>
public sealed class InvitationMail(
    PortalDbContext db,
    MailQueue mail,
    IOptions<PortalOptions> options,
    TimeProvider timeProvider)
{
    internal async Task EnqueueAsync(AppUser user, IssuedInvitation invitation, CancellationToken cancellationToken)
    {
        var station = await db.Stations.Select(s => new { s.Name, s.TimeZone }).SingleAsync(cancellationToken);
        var clock = StationClock.TryCreate(station.TimeZone, timeProvider);
        var expires = clock?.ToLocal(invitation.ExpiresAt) ?? invitation.ExpiresAt;
        var values = new Dictionary<string, string>
        {
            ["name"] = user.Name,
            ["station"] = station.Name,
            ["link"] = options.Value.InvitationLink(invitation.Token),
            ["expires"] = expires.ToString("dd/MM/yyyy HH:mm (zzz)", CultureInfo.InvariantCulture),
        };
        await mail.EnqueueAsync(
            user.StationId,
            new OutgoingMail(
                user.Email,
                user.Name,
                station.Name,
                ServerTexts.Get("mail.invitation.subject", values),
                ServerTexts.Get("mail.invitation.body", values)),
            invitation.ExpiresAt,
            cancellationToken);
    }
}
