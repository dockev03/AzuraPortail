namespace AzuraCastSimulator;

public enum StreamState
{
    Ok,

    /// <summary>Liquidsoap arrêté : Icecast diffuse son fichier de repli, sans titre.</summary>
    Fallback,

    Down,
}

/// <summary>Panne simulée : routes « /api », et flux public à part.</summary>
public sealed class SimFailure
{
    public int? Status { get; set; }

    public TimeSpan Delay { get; set; }

    public StreamState Stream { get; set; }
}
