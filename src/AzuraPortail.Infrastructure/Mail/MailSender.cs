using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace AzuraPortail.Infrastructure.Mail;

/// <summary>E-mail en texte brut.</summary>
public sealed record OutgoingMail(string To, string ToName, string FromName, string Subject, string Text);

public interface IMailSender
{
    Task SendAsync(OutgoingMail mail, CancellationToken cancellationToken);
}

public sealed class SmtpMailSender(IOptions<MailOptions> options) : IMailSender
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);

    public async Task SendAsync(OutgoingMail mail, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.Host) || string.IsNullOrWhiteSpace(settings.From))
        {
            throw new InvalidOperationException("Réglages 'Smtp:Host' et 'Smtp:From' absents.");
        }

        var authenticate = !string.IsNullOrEmpty(settings.User);
        if (authenticate && settings.Security == SmtpSecurity.None)
        {
            throw new InvalidOperationException("Identifiant SMTP refusé sans chiffrement.");
        }

        using var message = new MimeMessage();
        message.From.Add(new MailboxAddress(mail.FromName, settings.From));
        message.To.Add(new MailboxAddress(mail.ToName, mail.To));
        message.Subject = mail.Subject;
        message.Body = new TextPart("plain") { Text = mail.Text };

        using var client = new SmtpClient { Timeout = (int)_timeout.TotalMilliseconds };
        var security = settings.Security switch
        {
            SmtpSecurity.Tls => SecureSocketOptions.SslOnConnect,
            SmtpSecurity.None => SecureSocketOptions.None,
            _ => SecureSocketOptions.StartTls,
        };
        await client.ConnectAsync(settings.Host, settings.Port, security, cancellationToken);
        if (authenticate)
        {
            await client.AuthenticateAsync(settings.User!, settings.Password ?? string.Empty, cancellationToken);
        }

        await client.SendAsync(new SendRequest(message), cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}
