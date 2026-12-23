using System.Text.Json;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Persistence;

namespace AzuraPortail.Infrastructure.Audit;

/// <summary>La personne qui agit dans la requête en cours. Vide : commande lancée sur le serveur.</summary>
public sealed class AuditActor
{
    public Guid? Id { get; private set; }

    public string? Name { get; private set; }

    public void Set(Guid id, string name)
    {
        Id = id;
        Name = name;
    }
}

public sealed class AuditLog(PortalDbContext db, AuditActor actor, TimeProvider timeProvider)
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerOptions.Web);

    /// <summary>
    /// Ajoute une entrée, écrite au prochain enregistrement de l'appelant, donc dans la même transaction
    /// que l'action. <paramref name="before"/> et <paramref name="after"/> sont des vues choisies champ
    /// par champ, jamais des entités : aucun hachage ni jeton ne doit y entrer.
    /// </summary>
    public void Add(
        Guid stationId,
        string action,
        string objectType,
        Guid? objectId,
        string objectLabel,
        object? before = null,
        object? after = null) =>
        db.AuditEntries.Add(new AuditEntry
        {
            StationId = stationId,
            At = timeProvider.GetUtcNow(),
            ActorId = actor.Id,
            ActorName = actor.Name,
            Action = action,
            ObjectType = objectType,
            ObjectId = objectId,
            ObjectLabel = objectLabel,
            Before = Serialize(before),
            After = Serialize(after),
        });

    private static string? Serialize(object? value) =>
        value is null ? null : JsonSerializer.Serialize(value, _json);
}
