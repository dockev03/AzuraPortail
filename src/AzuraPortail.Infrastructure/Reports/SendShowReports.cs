using AzuraPortail.Core.Access;
using AzuraPortail.Core.Reports;
using AzuraPortail.Core.Time;
using AzuraPortail.Infrastructure.Devices;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Mail;
using AzuraPortail.Infrastructure.Persistence;
using AzuraPortail.Infrastructure.Texts;
using Microsoft.EntityFrameworkCore;

namespace AzuraPortail.Infrastructure.Reports;

/// <summary>
/// Envoie aux animateurs le rapport de leur émission terminée (PIL-05). La trace et les e-mails sont enregistrés
/// ensemble : un créneau n'est jamais envoyé deux fois.
/// </summary>
public sealed class SendShowReports(
    PortalDbContext db, ShowReports reports, MailQueue mail, TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "report.send";

    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    public async Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var station = await db.Stations.AsNoTracking().OrderBy(s => s.CreatedAt)
            .Select(s => new { s.Id, s.Name, s.TimeZone })
            .FirstOrDefaultAsync(cancellationToken);
        if (station is null || StationClock.TryCreate(station.TimeZone, timeProvider) is not { } clock)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();

        // La veille compte : un créneau peut passer minuit.
        var blocks = await reports.BlocksAsync(
            clock, clock.DateOf(now - ShowReportRules.Lookback).AddDays(-1), clock.DateOf(now), cancellationToken);
        var collected = await reports.CursorAsync("azuracast", cancellationToken);
        var studio = await reports.CursorAsync(StudioJournal.Source, cancellationToken);
        foreach (var block in blocks.Where(b => b.End <= now))
        {
            var unjudged = await reports.UnjudgedAsync(block, cancellationToken) > 0;
            if (!ShowReportRules.IsDue(block.End, now, block.IsLive, collected, studio, unjudged)
                || await db.ShowReports.AnyAsync(
                    r => r.Date == block.Date && r.BlockKey == block.Key, cancellationToken))
            {
                continue;
            }

            await SendAsync(station.Id, station.Name, clock, block, cancellationToken);
        }
    }

    private async Task SendAsync(
        Guid stationId,
        string stationName,
        StationClock clock,
        ShowBlock block,
        CancellationToken cancellationToken)
    {
        // Animateurs de cette émission seulement : un rôle sur toute la station n'en fait pas partie.
        var hosts = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.PasswordHash != null
                && u.Grants.Any(g => g.Role == Role.Host && g.ShowId == block.ShowId))
            .Select(u => new { u.Email, u.Name })
            .ToListAsync(cancellationToken);
        var data = await reports.BuildAsync(clock, block, cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.ShowReports.Add(new()
        {
            StationId = stationId,
            BlockKey = block.Key,
            Date = block.Date,
            ShowId = block.ShowId,
            Recipients = hosts.Count,
            IsComplete = data.Missing.Count == 0,
        });
        await db.SaveChangesAsync(cancellationToken);
        if (hosts.Count > 0)
        {
            var title = ShowReportDocument.Title(data);
            var attachment = new MailAttachment(
                ShowReportDocument.FileName(data), "application/pdf", ShowReportDocument.ToPdf(data));
            foreach (var host in hosts)
            {
                var body = ServerTexts.Get(
                    data.Missing.Count == 0 ? "report.mail.body" : "report.mail.body_incomplete",
                    new Dictionary<string, string> { ["name"] = host.Name, ["title"] = title });
                await mail.EnqueueAsync(
                    stationId,
                    new(host.Email, host.Name, stationName, $"{stationName} : {title}", body, attachment),
                    notAfter: null,
                    cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
