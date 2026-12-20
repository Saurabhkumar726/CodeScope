using CodeScope.AnalysisEngine;
using CodeScope.AnalysisEngine.Metadata;
using CodeScope.AnalysisEngine.Source;
using CodeScope.Domain.Enums;
using Xunit;

namespace CodeScope.AnalysisTests;

public class AnalyzerTests
{
    [Fact]
    public async Task ManagedMetadataAnalyzer_InspectsOwnAssembly()
    {
        var dllPath = typeof(ManagedMetadataAnalyzer).Assembly.Location;
        var ctx = new AnalysisContext
        {
            AnalysisRunId = Guid.NewGuid(),
            ArtifactPath = dllPath,
            OriginalFileName = Path.GetFileName(dllPath),
            ArtifactHash = "test-hash",
            Classification = ArtifactClassification.ManagedPe,
            WorkingDirectory = Path.GetTempPath()
        };

        var analyzer = new ManagedMetadataAnalyzer();
        var result = await analyzer.AnalyzeAsync(ctx, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Single(result.Assemblies);
        Assert.True(result.Assemblies[0].IsManaged);
        Assert.Contains(result.Assemblies[0].Types, t => t.Name == nameof(ManagedMetadataAnalyzer));
        Assert.NotEmpty(result.Dependencies);
    }

    [Fact]
    public async Task RoslynSourceAnalyzer_ParsesCSharpWithoutExecutingBuild()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"codescope_test_{Guid.NewGuid():N}.cs");
        await File.WriteAllTextAsync(tempFile, """
            namespace Demo;
            public interface IGreeter { string Greet(string name); }
            public sealed class Greeter : IGreeter
            {
                public string Greet(string name) => $"Hello, {name}";
            }
            """);

        try
        {
            var ctx = new AnalysisContext
            {
                AnalysisRunId = Guid.NewGuid(),
                ArtifactPath = tempFile,
                OriginalFileName = Path.GetFileName(tempFile),
                ArtifactHash = "src-hash",
                Classification = ArtifactClassification.CSharpSource,
                WorkingDirectory = Path.GetTempPath()
            };

            var analyzer = new RoslynSourceAnalyzer();
            var result = await analyzer.AnalyzeAsync(ctx, CancellationToken.None);

            Assert.True(result.Succeeded);
            Assert.Single(result.Assemblies);
            Assert.Contains(result.Assemblies[0].Types, t => t.FullName == "Demo.Greeter");
            Assert.Contains(result.Assemblies[0].Types, t => t.FullName == "Demo.IGreeter");
            Assert.Contains(result.Dependencies, d => d.SourceName == "Demo.Greeter" && d.TargetName == "IGreeter");
        }
        finally
        {
            File.Delete(tempFile);
        }
    }
}
