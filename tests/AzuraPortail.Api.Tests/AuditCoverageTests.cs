using System.Text.RegularExpressions;
using AzuraPortail.Core.Audit;
using AzuraPortail.Infrastructure.Texts;
using Xunit;

namespace AzuraPortail.Api.Tests;

public sealed partial class AuditCoverageTests
{
    [Fact]
    public void Every_listed_action_has_a_label() =>
        Assert.DoesNotContain(AuditActions.All, code => ServerTexts.Find("audit.action." + code) is null);

    /// <summary>Une action écrite en toutes lettres échapperait à la liste, au filtre et aux libellés.</summary>
    [Fact]
    public void No_call_writes_an_action_outside_the_list()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AzuraPortail.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        var unknown = Directory.EnumerateFiles(Path.Combine(root.FullName, "src"), "*.cs", SearchOption.AllDirectories)
            .SelectMany(file => AuditCall().Matches(File.ReadAllText(file)))
            .SelectMany(call => Code().Matches(call.Value))
            .Select(code => code.Groups[1].Value)
            .Where(code => !AuditActions.All.Contains(code));

        Assert.Empty(unknown);
    }

    [GeneratedRegex(@"(?:\b[Aa]udit\.Add|\bRecord)\([^;{]*")]
    private static partial Regex AuditCall();

    [GeneratedRegex("\"([a-z_]+\\.[a-z_]+)\"")]
    private static partial Regex Code();
}
