using AzuraPortail.Api.Accounts;
using AzuraPortail.Infrastructure;
using AzuraPortail.Infrastructure.Accounts;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Api;

/// <summary>
/// « create-admin » : appelée par le script d'installation, sans question. Le lien est la seule ligne
/// écrite sur la sortie standard ; les explications vont sur la sortie d'erreur.
/// </summary>
public static class CreateAdminCommand
{
    public const string Name = "create-admin";

    private const string NewLinkFlag = "--new-link";

    private const string Usage =
        "Usage : create-admin <e-mail> [--name <nom>] [--station-name <nom> --time-zone <fuseau IANA>"
        + " [--language <langue>]] [--new-link]";

    /// <summary>Renvoie le code de sortie : 0 fait ou déjà fait, 1 refusé, 2 mauvais arguments.</summary>
    public static async Task<int> RunAsync(
        IServiceProvider services,
        string[] arguments,
        TextWriter output,
        TextWriter messages,
        CancellationToken cancellationToken = default)
    {
        if (arguments is not [var email, .. var rest]
            || !AccountEndpoints.IsEmail(email)
            || !TryParse(rest, out var options, out var newLink))
        {
            await messages.WriteLineAsync(Usage);
            return 2;
        }

        options.TryGetValue("--station-name", out var stationName);
        options.TryGetValue("--time-zone", out var timeZone);
        var settings = string.IsNullOrWhiteSpace(stationName) || string.IsNullOrWhiteSpace(timeZone)
            ? null
            : new StationSettings(stationName.Trim(), timeZone, options.GetValueOrDefault("--language", "fr"));

        await using var scope = services.CreateAsyncScope();
        var portal = scope.ServiceProvider.GetRequiredService<IOptions<PortalOptions>>().Value;
        _ = portal.InvitationLink(string.Empty); // Échoue avant toute écriture si l'adresse manque.

        var (outcome, invitation) = await scope.ServiceProvider.GetRequiredService<FirstAdminService>().RunAsync(
            email, options.GetValueOrDefault("--name", email), settings, newLink, cancellationToken);
        if (outcome == FirstAdminOutcome.LinkCreated)
        {
            await messages.WriteLineAsync("Lien à usage unique, valable 48 h :");
            await output.WriteLineAsync(portal.InvitationLink(invitation!.Token));
            return 0;
        }

        await messages.WriteLineAsync(outcome switch
        {
            FirstAdminOutcome.AlreadyDone =>
                "Un admin est déjà en service, rien à faire. Pour lui créer un nouveau lien : " + NewLinkFlag,
            FirstAdminOutcome.StationMissing => "Station absente : --station-name et --time-zone sont obligatoires.",
            FirstAdminOutcome.InvalidTimeZone => "Fuseau inconnu. Exemple attendu : Europe/Paris.",
            _ => "Cette adresse n'est pas celle d'un admin actif.",
        });
        return outcome == FirstAdminOutcome.AlreadyDone ? 0 : 1;
    }

    private static bool TryParse(
        string[] arguments,
        out Dictionary<string, string> options,
        out bool newLink)
    {
        options = new(StringComparer.Ordinal);
        newLink = false;
        for (var i = 0; i < arguments.Length; i++)
        {
            if (arguments[i] == NewLinkFlag)
            {
                newLink = true;
            }
            else if (arguments[i] is "--name" or "--station-name" or "--time-zone" or "--language"
                && i + 1 < arguments.Length)
            {
                options[arguments[i]] = arguments[++i];
            }
            else
            {
                return false;
            }
        }

        return true;
    }
}
