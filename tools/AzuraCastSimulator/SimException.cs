namespace AzuraCastSimulator;

/// <summary>Refus renvoyé au client dans le format d'erreur du plugin.</summary>
public sealed class SimException(int status, string code, string message, IReadOnlyList<string>? media = null)
    : Exception(message)
{
    public int Status { get; } = status;

    public string Code { get; } = code;

    public IReadOnlyList<string> Media { get; } = media ?? [];
}
