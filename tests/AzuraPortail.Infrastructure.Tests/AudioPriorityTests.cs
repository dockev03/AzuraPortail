using AzuraPortail.Infrastructure.Audio;
using Microsoft.Extensions.Options;
using Xunit;

namespace AzuraPortail.Infrastructure.Tests;

public sealed class AudioPriorityTests
{
    /// <summary>L'antenne d'abord : FFmpeg ne dispute pas le processeur à l'encodage d'AzuraCast.</summary>
    [Fact]
    public async Task Audio_tools_run_below_the_priority_of_the_air()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "L'outil factice est un script shell.");
        var folder = Directory.CreateTempSubdirectory("priority");
        try
        {
            var tool = Path.Combine(folder.FullName, "outil.sh");
            var seen = Path.Combine(folder.FullName, "nice");
            await File.WriteAllTextAsync(
                tool, $"#!/bin/sh\nsleep 1\nnice > '{seen}'\n", TestContext.Current.CancellationToken);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(tool, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }

            var probe = new AudioProbe(Options.Create(new AudioOptions { FFmpeg = tool, FFprobe = tool }));
            await Record.ExceptionAsync(
                () => probe.FinePeaksAsync(tool, TestContext.Current.CancellationToken));

            var nice = await File.ReadAllTextAsync(seen, TestContext.Current.CancellationToken);
            Assert.True(int.Parse(nice.Trim(), System.Globalization.CultureInfo.InvariantCulture) > 0, nice);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
