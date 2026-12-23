using Xunit;

namespace AzuraPortail.Core.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    public void Core_depends_only_on_the_base_library()
    {
        var references = typeof(Station).Assembly.GetReferencedAssemblies();

        Assert.All(references, reference => Assert.StartsWith("System.", reference.Name));
    }
}
