using CodeScope.Application.Services;
using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;
using Xunit;

namespace CodeScope.UnitTests;

public class DependencyCycleDetectorTests
{
    [Fact]
    public void FindCycles_DetectsSimpleProjectCycle()
    {
        var edges = new[]
        {
            new DependencyRecord { SourceName = "A", TargetName = "B", Kind = DependencyKind.ProjectReference },
            new DependencyRecord { SourceName = "B", TargetName = "C", Kind = DependencyKind.ProjectReference },
            new DependencyRecord { SourceName = "C", TargetName = "A", Kind = DependencyKind.ProjectReference }
        };

        var cycles = DependencyCycleDetector.FindCycles(edges);
        Assert.Single(cycles);
        Assert.Contains("A", cycles[0]);
        Assert.Contains("B", cycles[0]);
        Assert.Contains("C", cycles[0]);
    }

    [Fact]
    public void FindCycles_ReturnsEmptyForAcyclicGraph()
    {
        var edges = new[]
        {
            new DependencyRecord { SourceName = "API", TargetName = "Application", Kind = DependencyKind.ProjectReference },
            new DependencyRecord { SourceName = "Application", TargetName = "Domain", Kind = DependencyKind.ProjectReference }
        };

        var cycles = DependencyCycleDetector.FindCycles(edges);
        Assert.Empty(cycles);
    }
}
