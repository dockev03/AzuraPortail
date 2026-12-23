namespace AzuraCastSimulator;

/// <summary>Panne simulée sur les routes « /api ».</summary>
public sealed class SimFailure
{
    public int? Status { get; set; }

    public TimeSpan Delay { get; set; }
}
