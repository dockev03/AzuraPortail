using System.Text.Json;
using AzuraPortail.Infrastructure.Jobs;
using AzuraPortail.Infrastructure.Security;

namespace AzuraPortail.Infrastructure.Mail;

/// <summary>Contenu d'un travail d'envoi : chiffré, car un e-mail peut porter un lien secret.</summary>
internal sealed record SealedMail(byte[] Data);

internal sealed record PendingMail(OutgoingMail Mail, DateTimeOffset? NotAfter);

/// <summary>
/// Met un e-mail en file, dans la transaction en cours : rien n'attend le serveur SMTP.
/// </summary>
public sealed class MailQueue(JobQueue queue, SecretProtector protector)
{
    /// <summary>30 s, 2 min, 8 min, 32 min puis chaque heure : environ un jour.</summary>
    public const int MaxAttempts = 28;

    /// <param name="notAfter">Au-delà, l'envoi est abandonné : le contenu n'a plus d'intérêt.</param>
    public Task EnqueueAsync(
        Guid stationId,
        OutgoingMail mail,
        DateTimeOffset? notAfter,
        CancellationToken cancellationToken)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(new PendingMail(mail, notAfter), JsonSerializerOptions.Web);
        return queue.EnqueueAsync(
            SendMail.Type,
            new SealedMail(protector.Protect(plain, SendMail.Type)),
            stationId,
            maxAttempts: MaxAttempts,
            cancellationToken: cancellationToken);
    }
}

/// <summary>
/// Envoie un e-mail en file. Un arrêt entre l'envoi et l'enregistrement peut le faire partir deux fois.
/// </summary>
public sealed class SendMail(IMailSender sender, SecretProtector protector, TimeProvider timeProvider) : IJobHandler
{
    public const string Type = "mail.send";

    public Task HandleAsync(Job job, CancellationToken cancellationToken)
    {
        var plain = protector.Unprotect(job.ReadPayload<SealedMail>().Data, Type);
        var pending = JsonSerializer.Deserialize<PendingMail>(plain, JsonSerializerOptions.Web)!;
        return pending.NotAfter is { } limit && limit <= timeProvider.GetUtcNow()
            ? Task.CompletedTask
            : sender.SendAsync(pending.Mail, cancellationToken);
    }
}
