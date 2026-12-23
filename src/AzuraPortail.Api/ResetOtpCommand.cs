using AzuraPortail.Api.Accounts;
using AzuraPortail.Infrastructure;
using AzuraPortail.Infrastructure.Accounts;
using AzuraPortail.Infrastructure.Security;
using Microsoft.Extensions.Options;

namespace AzuraPortail.Api;

/// <summary>
/// « reset-otp » : dernier recours quand le seul admin a perdu son téléphone. Depuis le serveur
/// seulement, journalisé, avec un e-mail à la personne.
/// </summary>
public static class ResetOtpCommand
{
    public const string Name = "reset-otp";

    /// <summary>Renvoie le code de sortie : 0 fait, 1 refusé, 2 mauvais arguments.</summary>
    public static async Task<int> RunAsync(
        IServiceProvider services,
        string[] arguments,
        TextWriter messages,
        CancellationToken cancellationToken = default)
    {
        if (arguments is not [var email] || !AccountEndpoints.IsEmail(email))
        {
            await messages.WriteLineAsync("Usage : reset-otp <e-mail>");
            return 2;
        }

        await using var scope = services.CreateAsyncScope();

        // L'e-mail à la personne en a besoin : échoue avant toute écriture.
        _ = scope.ServiceProvider.GetRequiredService<SecretProtector>();
        _ = scope.ServiceProvider.GetRequiredService<IOptions<PortalOptions>>().Value.Link("/");

        var error = await scope.ServiceProvider.GetRequiredService<AccountService>()
            .ResetOtpFromServerAsync(email, cancellationToken);
        await messages.WriteLineAsync(error switch
        {
            null => "Double authentification effacée, sessions fermées. À réactiver à la prochaine connexion.",
            AccountError.OtpNotActive => "La double authentification n'est pas active pour cette adresse.",
            _ => "Aucun compte avec cette adresse.",
        });
        return error is null ? 0 : 1;
    }
}
