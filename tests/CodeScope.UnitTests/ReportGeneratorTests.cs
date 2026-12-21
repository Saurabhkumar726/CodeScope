using CodeScope.Application.Services;
using CodeScope.Contracts.V1;
using Xunit;

namespace CodeScope.UnitTests;

public class ReportGeneratorTests
{
    [Fact]
    public void ReportGenerator_ProducesValidSarifAndCycloneDx()
    {
        var run = new AnalysisRunDto(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "Sample.dll", "abc123def456", "Completed", "full", "0.1.0",
            "Summary", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            [], new Dictionary<string, string>());

        var assemblies = new[]
        {
            new AssemblyDto(Guid.NewGuid(), run.Id, "Sample", "1.0.0.0", "neutral", "", "net10.0", "Sample.dll", "v4.0", true, "managed-dotnet-assembly", 3)
        };

        var graph = new DependencyGraphDto(
            run.Id,
            [new("Sample", "Sample", "source"), new("System.Runtime", "System.Runtime", "AssemblyReference")],
            [new("Sample", "System.Runtime", "AssemblyReference", "10.0.0.0", "token 0x23000001", false, "High")],
            []);

        var findings = new[]
        {
            new FindingDto(Guid.NewGuid(), run.Id, "CS0003", "1.1.0", "Legacy ref", "Medium", "High", "Sample.dll", "evidence", "explanation", false, "Open")
        };

        var generator = new ReportGenerator();

        var sarif = generator.GenerateSarif(run, findings);
        Assert.Contains("\"version\": \"2.1.0\"", sarif);
        Assert.Contains("\"CS0003\"", sarif);

        var sbom = generator.GenerateCycloneDxSbom(run, assemblies, graph);
        Assert.Contains("\"bomFormat\": \"CycloneDX\"", sbom);
        Assert.Contains("\"specVersion\": \"1.5\"", sbom);
        Assert.Contains("\"System.Runtime\"", sbom);
        Assert.Contains("\"licenses\"", sbom);
        Assert.Contains("MIT", sbom);
    }
}
