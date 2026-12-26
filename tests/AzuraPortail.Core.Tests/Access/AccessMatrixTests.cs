using AzuraPortail.Core.Access;
using Xunit;

namespace AzuraPortail.Core.Tests.Access;

/// <summary>Recopie la matrice de SECURITY.md, avec ses mots : un test par case.</summary>
public sealed class AccessMatrixTests
{
    private static readonly Role[] _columns =
    [
        Role.Contributor, Role.Editor, Role.Host, Role.MusicProgrammer,
        Role.StationManager, Role.Sales, Role.Admin,
    ];

    private static readonly (PortalAction Action, string[] Cells)[] _rows =
    [
        (PortalAction.SubmitSegments, ["ses émissions", "non", "ses émissions", "non", "oui", "non", "oui"]),
        (PortalAction.ViewOthersSegments, ["non", "tâches confiées", "ses émissions", "non", "oui", "non", "oui"]),
        (PortalAction.ApproveSegments, ["non", "non", "si délégué", "non", "oui", "non", "oui"]),
        (PortalAction.Rundown, ["lecture", "non", "ses émissions", "lecture", "oui", "non", "oui"]),
        (PortalAction.PublishSchedule, ["non", "non", "non", "non", "oui", "non", "oui"]),
        (PortalAction.MusicLibrary, ["non", "non", "lecture", "oui", "lecture", "non", "oui"]),
        (PortalAction.Campaigns, ["non", "non", "non", "non", "lecture", "oui", "oui"]),
        (PortalAction.ListenArchive,
            ["ses passages", "non", "ses émissions", "non", "oui", "extraits de campagne", "oui"]),
        (PortalAction.ModerateMessages, ["non", "non", "ses émissions", "non", "oui", "non", "oui"]),
        (PortalAction.ManageSettings, ["non", "non", "non", "non", "non", "non", "oui"]),
        (PortalAction.ApproveCampaigns, ["non", "non", "non", "non", "oui", "non", "oui"]),
        (PortalAction.AdBreaks, ["non", "non", "non", "non", "oui", "lecture", "oui"]),
        (PortalAction.Planning, ["non", "non", "ses émissions", "non", "oui", "non", "oui"]),
        (PortalAction.ManagePlanning, ["non", "non", "non", "non", "oui", "non", "oui"]),
        (PortalAction.BookStudio, ["oui", "oui", "oui", "non", "oui", "non", "oui"]),
        (PortalAction.ManageBookings, ["non", "non", "non", "non", "oui", "non", "oui"]),
        (PortalAction.QuotaRules, ["non", "non", "non", "non", "oui", "non", "oui"]),
        (PortalAction.Statistics, ["non", "non", "ses émissions", "non", "oui", "non", "oui"]),
        (PortalAction.AirLog, ["non", "non", "non", "oui", "oui", "non", "oui"]),
    ];

    public static TheoryData<PortalAction, Role, string> Cells()
    {
        var data = new TheoryData<PortalAction, Role, string>();
        foreach (var (action, cells) in _rows)
        {
            for (var column = 0; column < _columns.Length; column++)
            {
                data.Add(action, _columns[column], cells[column]);
            }
        }

        return data;
    }

    [Fact]
    public void Every_cell_is_covered() =>
        Assert.Equal(
            Enum.GetValues<PortalAction>().Length * Enum.GetValues<Role>().Length,
            Cells().Count);

    [Theory]
    [MemberData(nameof(Cells))]
    public void Cell(PortalAction action, Role role, string cell)
    {
        var show = Guid.NewGuid();
        var wholeStation = new EffectiveRights([new Grant(role, null)], otpActive: true);
        var oneShow = new EffectiveRights([new Grant(role, show)], otpActive: true);

        var (read, write, stationWide, condition) = cell switch
        {
            "non" => (false, false, false, AccessCondition.None),
            "lecture" => (true, false, true, AccessCondition.None),
            "oui" => (true, true, true, AccessCondition.None),
            "ses émissions" => (true, true, false, AccessCondition.None),
            "tâches confiées" => (true, true, true, AccessCondition.AssignedTask),
            "si délégué" => (true, true, true, AccessCondition.ApprovalDelegated),
            "ses passages" => (true, true, true, AccessCondition.OwnAiring),
            "extraits de campagne" => (true, true, true, AccessCondition.CampaignExtract),
            _ => throw new ArgumentOutOfRangeException(nameof(cell), cell, "Case inconnue."),
        };

        foreach (var rights in new[] { wholeStation, oneShow })
        {
            Assert.Equal(read, rights.Allows(action, AccessLevel.Read, show, condition));
            Assert.Equal(write, rights.Allows(action, AccessLevel.Write, show, condition));
        }

        Assert.Equal(read && stationWide, wholeStation.Allows(action, AccessLevel.Read, null, condition));
        Assert.False(oneShow.Allows(action, AccessLevel.Read, null, condition));
        Assert.False(oneShow.Allows(action, AccessLevel.Read, Guid.NewGuid(), condition));

        if (condition != AccessCondition.None)
        {
            Assert.False(wholeStation.Allows(action, AccessLevel.Read, show));
        }
    }
}
