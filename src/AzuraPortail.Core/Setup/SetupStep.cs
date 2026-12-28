namespace AzuraPortail.Core.Setup;

/// <summary>Étapes de l'assistant de première configuration (INS-05). Enregistrées en bits sur la station.</summary>
[Flags]
public enum SetupStep
{
    None = 0,
    Admin = 1,
    Station = 2,
    Theme = 4,
    Azuracast = 8,
    Mail = 16,
}

public static class SetupSteps
{
    public static readonly IReadOnlyList<SetupStep> All =
        [SetupStep.Admin, SetupStep.Station, SetupStep.Theme, SetupStep.Azuracast, SetupStep.Mail];

    public static IReadOnlyList<SetupStep> In(SetupStep done) => [.. All.Where(step => done.HasFlag(step))];

    public static bool Complete(SetupStep done) => All.All(step => done.HasFlag(step));

    /// <summary>Les liaisons ne sont validées que par leur test, jamais sur parole.</summary>
    public static bool ConfirmedByHand(SetupStep step) =>
        step is SetupStep.Admin or SetupStep.Station or SetupStep.Theme;
}
