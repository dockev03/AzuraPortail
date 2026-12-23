namespace AzuraPortail.Infrastructure.Mail;

public enum SmtpSecurity
{
    /// <summary>STARTTLS exigé (port 587 en général).</summary>
    StartTls,

    /// <summary>TLS dès la connexion (port 465 en général).</summary>
    Tls,

    /// <summary>En clair et sans identifiant : serveur de test local seulement.</summary>
    None,
}

/// <summary>Section « Smtp » de la configuration.</summary>
public sealed class MailOptions
{
    public const string Section = "Smtp";

    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    public SmtpSecurity Security { get; set; } = SmtpSecurity.StartTls;

    public string? User { get; set; }

    /// <summary>Jamais journalisé.</summary>
    public string? Password { get; set; }

    public string? From { get; set; }
}
