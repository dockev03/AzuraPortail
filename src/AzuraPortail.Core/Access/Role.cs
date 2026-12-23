namespace AzuraPortail.Core.Access;

/// <summary>Rôles cumulables. Droits dans <see cref="AccessMatrix"/>.</summary>
public enum Role
{
    /// <summary>Chroniqueur.</summary>
    Contributor,

    /// <summary>Monteur.</summary>
    Editor,

    /// <summary>Animateur.</summary>
    Host,

    /// <summary>Programmateur musical.</summary>
    MusicProgrammer,

    /// <summary>Responsable d'antenne.</summary>
    StationManager,

    /// <summary>Commercial.</summary>
    Sales,

    Admin,
}
