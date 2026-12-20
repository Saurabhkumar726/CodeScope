using CodeScope.Domain.Entities;
using Xunit;

namespace CodeScope.UnitTests;

public class ArchitectureBoundaryTests
{
    [Fact]
    public void Domain_HasNoForbiddenDependencies()
    {
        var referencedAssemblies = typeof(Workspace).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToList();

        Assert.DoesNotContain(referencedAssemblies, n => n.StartsWith("CodeScope.Infrastructure", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedAssemblies, n => n.StartsWith("CodeScope.API", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedAssemblies, n => n.StartsWith("CodeScope.AnalysisEngine", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedAssemblies, n => n.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedAssemblies, n => n.StartsWith("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedAssemblies, n => n.StartsWith("ICSharpCode.Decompiler", StringComparison.OrdinalIgnoreCase));
    }
}
