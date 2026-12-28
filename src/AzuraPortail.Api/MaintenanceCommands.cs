using AzuraPortail.Core.Maintenance;
using AzuraPortail.Infrastructure.Maintenance;
using AzuraPortail.Infrastructure.Notifications;
using AzuraPortail.Infrastructure.Setup;

namespace AzuraPortail.Api;

/// <summary>
/// Commandes appelées par <c>deploy/azuraportail.sh</c>, depuis le serveur seulement. Code de sortie : 0 oui ou
/// fait, 1 non, 2 mauvais arguments. Toute autre valeur est une panne, que le script traite comme un refus.
/// </summary>
public static class MaintenanceCommands
{
    /// <summary>Le portail peut-il s'arrêter maintenant, sans gêner un direct ?</summary>
    public const string UpdateCheck = "update-check";

    /// <summary>Cette version connaît-elle toutes les migrations de la base ?</summary>
    public const string SchemaCheck = "schema-check";

    /// <summary>À lancer sur une base revenue en arrière, avant d'ouvrir le portail.</summary>
    public const string AfterRestore = "after-restore";

    public const string BackupAlert = "backup-alert";

    /// <summary>La clé d'API saisie ouvre-t-elle ce qu'il faut, et pas plus ?</summary>
    public const string LinkCheck = "link-check";

    public static bool Knows(string name) =>
        name is UpdateCheck or SchemaCheck or AfterRestore or BackupAlert or LinkCheck;

    public static async Task<int> RunAsync(
        IServiceProvider services,
        string[] arguments,
        TextWriter messages,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var maintenance = scope.ServiceProvider.GetRequiredService<MaintenanceService>();
        switch (arguments)
        {
            case [UpdateCheck]:
                var verdict = await maintenance.CheckUpdateAsync(cancellationToken);
                await messages.WriteLineAsync(verdict switch
                {
                    UpdateVerdict.Allowed => "Aucun direct en cours ni prévu dans les 10 min.",
                    UpdateVerdict.Live => "Un direct est en cours.",
                    UpdateVerdict.LivePlanned => "La grille prévoit un direct maintenant ou dans les 10 min.",
                    _ => "AzuraCast ne répond pas : impossible de savoir si un direct est en cours.",
                });
                return verdict == UpdateVerdict.Allowed ? 0 : 1;

            case [SchemaCheck]:
                var unknown = await maintenance.UnknownMigrationsAsync(cancellationToken);
                if (unknown.Count > 0)
                {
                    await messages.WriteLineAsync("Base plus récente que cette version : " + string.Join(", ", unknown));
                }

                return unknown.Count == 0 ? 0 : 1;

            case [AfterRestore]:
                await maintenance.CleanRestoredAsync(cancellationToken);
                await messages.WriteLineAsync(
                    "Sessions fermées, appareils de confiance et invitations oubliés, e-mails en attente abandonnés.");
                return 0;

            case [LinkCheck]:
                var checks = await scope.ServiceProvider.GetRequiredService<LinkTests>()
                    .LinkAsync(cancellationToken);
                foreach (var check in checks)
                {
                    await messages.WriteLineAsync($"{check.Name} : {check.Code ?? "ok"}");
                }

                return checks.All(check => check.Code is null) ? 0 : 1;

            case [BackupAlert, "backup" or "verify"]:
                await maintenance.AlertAsync(
                    arguments[1] == "backup" ? NotificationType.BackupFailed : NotificationType.BackupUnusable,
                    cancellationToken);
                return 0;

            default:
                await messages.WriteLineAsync(
                    $"Usage : {UpdateCheck} | {SchemaCheck} | {AfterRestore} | {BackupAlert} <backup|verify> | {LinkCheck}");
                return 2;
        }
    }
}
