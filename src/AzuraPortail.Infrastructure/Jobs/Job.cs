using System.Text.Json;
using AzuraPortail.Core;

namespace AzuraPortail.Infrastructure.Jobs;

public static class JobStatus
{
    public const string Pending = "pending";
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";
}

/// <summary>Un travail de la file. Modifié seulement par <see cref="JobQueue"/>.</summary>
public sealed class Job : Entity
{
    /// <summary>Facultatif : certains travaux existent avant la station (ADR-16).</summary>
    public Guid? StationId { get; set; }

    public required string Type { get; set; }

    /// <summary>JSON. Jamais écrit dans les journaux.</summary>
    public required string Payload { get; set; }

    public string Status { get; set; } = JobStatus.Pending;

    public DateTimeOffset RunAt { get; set; }

    public int Attempts { get; set; }

    public int MaxAttempts { get; set; }

    /// <summary>Un seul travail par clé tant que la ligne n'est pas purgée.</summary>
    public string? DedupKey { get; set; }

    /// <summary>Change à chaque prise : un worker dépossédé ne peut plus clôturer.</summary>
    public Guid? LeaseId { get; set; }

    public DateTimeOffset? LeasedUntil { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    public string? LastError { get; set; }

    public T ReadPayload<T>() =>
        JsonSerializer.Deserialize<T>(Payload, JsonSerializerOptions.Web)
        ?? throw new JsonException("Contenu du travail vide.");
}
