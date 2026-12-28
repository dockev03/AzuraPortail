using System.Net.Sockets;
using AzuraPortail.Infrastructure.AzuraCast;
using AzuraPortail.Infrastructure.Mail;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Infrastructure.Setup;

/// <summary>Liaison AzuraCast telle que réglée sur le serveur, sans la clé.</summary>
public sealed record AzuraCastSettingsView(string? Address, int StationId, bool HasKey, bool Configured);

/// <summary>Envoi d'e-mails tel que réglé sur le serveur, sans identifiant ni mot de passe.</summary>
public sealed record MailSettingsView(
    string? Host, int Port, SmtpSecurity Security, string? From, bool HasUser, bool HasPassword, bool Configured);

/// <param name="Code">Motif de l'échec, stable et traduit par le site. Nul : réussi.</param>
public sealed record LinkCheck(string Name, string? Code);

public static class SmtpErrors
{
    public const string NotConfigured = "smtp_not_configured";
    public const string Insecure = "smtp_insecure";
    public const string Unreachable = "smtp_unreachable";
    public const string Timeout = "smtp_timeout";
    public const string Tls = "smtp_tls";
    public const string Unsupported = "smtp_unsupported";
    public const string Auth = "smtp_auth";
    public const string Rejected = "smtp_rejected";
    public const string Failed = "smtp_failed";
}

/// <summary>
/// Essais de liaison. Aucun paramètre ne vient du navigateur : seuls les réglages du serveur sont joints,
/// l'essai ne peut donc pas servir à sonder le réseau. Le message d'une exception n'est ni rendu ni
/// journalisé : il peut reprendre la réponse du serveur distant.
/// </summary>
public sealed partial class LinkTests(
    IAzuraCastClient azuraCast,
    IAzuraCastPluginClient plugin,
    IMailSender mail,
    IOptions<AzuraCastOptions> azuraCastOptions,
    IOptions<MailOptions> mailOptions,
    ILogger<LinkTests> logger)
{
    public const string Media = "media";
    public const string Plugin = "plugin";
    public const string Admin = "admin";
    public const string Folder = "folder";
    public const string ExcessRight = "azuracast_excess_right";

    public AzuraCastSettingsView AzuraCastSettings
    {
        get
        {
            var options = azuraCastOptions.Value;
            var root = options.Root;
            var hasKey = !string.IsNullOrEmpty(options.ApiKey);
            // Sans chemin ni identifiant éventuels de l'adresse.
            return new(
                root?.GetLeftPart(UriPartial.Authority).Replace(
                    root.UserInfo + "@", string.Empty, StringComparison.Ordinal),
                options.StationId,
                hasKey,
                root is not null && hasKey && options.StationId > 0);
        }
    }

    public MailSettingsView MailSettings
    {
        get
        {
            var options = mailOptions.Value;
            return new(
                options.Host, options.Port, options.Security, options.From,
                !string.IsNullOrEmpty(options.User), !string.IsNullOrEmpty(options.Password),
                !string.IsNullOrWhiteSpace(options.Host) && !string.IsNullOrWhiteSpace(options.From));
        }
    }

    /// <summary>
    /// Deux lectures authentifiées, sans écriture : rien ne touche à l'antenne. Les routes publiques
    /// d'AzuraCast ne sont pas utilisées, elles ne prouveraient pas la clé.
    /// </summary>
    public async Task<IReadOnlyList<LinkCheck>> AzuraCastAsync(CancellationToken cancellationToken)
    {
        if (!AzuraCastSettings.Configured)
        {
            return [new(Media, AzuraCastErrors.NotConfigured), new(Plugin, AzuraCastErrors.NotConfigured)];
        }

        return
        [
            new(Media, await AzuraCastFailureAsync(azuraCast.GetPlaylistsAsync, cancellationToken)),
            new(Plugin, await AzuraCastFailureAsync(plugin.GetHealthAsync, cancellationToken)),
        ];
    }

    /// <summary>
    /// Pour la commande « link » du serveur : les deux lectures de l'assistant, un droit d'administration
    /// en trop, puis le dossier <c>portail/</c>, créé s'il manque. Rien d'autre n'est écrit dans AzuraCast.
    /// </summary>
    public async Task<IReadOnlyList<LinkCheck>> LinkAsync(CancellationToken cancellationToken)
    {
        var checks = new List<LinkCheck>(await AzuraCastAsync(cancellationToken));
        if (checks.Any(check => check.Code is not null))
        {
            return checks;
        }

        if (await azuraCast.HasAdminAccessAsync(cancellationToken))
        {
            checks.Add(new(Admin, ExcessRight));
            return checks;
        }

        checks.Add(new(Folder, await AzuraCastFailureAsync(EnsureFolderAsync, cancellationToken)));
        return checks;
    }

    private async Task<bool> EnsureFolderAsync(CancellationToken cancellationToken)
    {
        var entries = await azuraCast.ListDirectoryAsync(string.Empty, cancellationToken);
        if (!entries.Any(entry => entry.Path == PortalPaths.Root))
        {
            await azuraCast.CreateDirectoryAsync(string.Empty, PortalPaths.Root, cancellationToken);
        }

        return true;
    }

    /// <summary>Envoi direct, sans file, pour rendre le résultat tout de suite.</summary>
    public async Task<string?> MailAsync(OutgoingMail message, CancellationToken cancellationToken)
    {
        var settings = MailSettings;
        if (!settings.Configured)
        {
            return SmtpErrors.NotConfigured;
        }

        if (settings.HasUser && settings.Security == SmtpSecurity.None)
        {
            return SmtpErrors.Insecure;
        }

        try
        {
            await mail.SendAsync(message, cancellationToken);
            return null;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogMailFailure(logger, exception.GetType().Name);
            return exception switch
            {
                SslHandshakeException => SmtpErrors.Tls,
                AuthenticationException => SmtpErrors.Auth,
                NotSupportedException => SmtpErrors.Unsupported,
                SmtpCommandException => SmtpErrors.Rejected,
                TimeoutException or OperationCanceledException => SmtpErrors.Timeout,
                SocketException or IOException => SmtpErrors.Unreachable,
                _ => SmtpErrors.Failed,
            };
        }
    }

    private static async Task<string?> AzuraCastFailureAsync<T>(
        Func<CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        try
        {
            await read(cancellationToken);
            return null;
        }
        catch (AzuraCastException exception)
        {
            // Un code venu de la réponse distante n'est pas repris tel quel.
            return exception.Code is AzuraCastErrors.Unreachable or AzuraCastErrors.Timeout
                or AzuraCastErrors.Unauthorized or AzuraCastErrors.NotFound or AzuraCastErrors.InvalidResponse
                ? exception.Code
                : AzuraCastErrors.Rejected;
        }
    }

    [LoggerMessage(LogLevel.Warning, "Essai d'envoi d'e-mail en échec ({Kind}).")]
    private static partial void LogMailFailure(ILogger logger, string kind);
}
