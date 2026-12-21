using CodeScope.Application.Services;
using CodeScope.Contracts.V1;
using Xunit;

namespace CodeScope.UnitTests;

public class ConfigAndMarkdownTests
{
    [Fact]
    public void ConfigInventoryExtractor_RedactsSensitiveValues()
    {
        var json = """
            {
              "ConnectionStrings": { "Default": "Server=prod;Password=supersecret;" },
              "Auth": { "ApiKey": "sk-123456", "Enabled": true },
              "Logging": { "LogLevel": { "Default": "Information" } }
            }
            """;

        var entries = ConfigInventoryExtractor.ExtractRedacted("appsettings.json", json);

        var conn = entries.Single(e => e.KeyPath == "ConnectionStrings:Default");
        Assert.True(conn.Redacted);
        Assert.Equal("***REDACTED***", conn.PreviewValue);

        var apiKey = entries.Single(e => e.KeyPath == "Auth:ApiKey");
        Assert.True(apiKey.Redacted);
        Assert.Equal("***REDACTED***", apiKey.PreviewValue);

        var log = entries.Single(e => e.KeyPath == "Logging:LogLevel:Default");
        Assert.False(log.Redacted);
        Assert.Equal("Information", log.PreviewValue);
    }

    [Fact]
    public void ReportGenerator_ProducesMarkdownWithMermaidDiagram()
    {
        var run = new AnalysisRunDto(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "Demo.dll", "abc", "Completed", "full", "0.1.0",
            "ok", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            [], new Dictionary<string, string>());
        var graph = new DependencyGraphDto(
            run.Id,
            [new("Demo", "Demo", "source"), new("Core", "Core", "AssemblyReference")],
            [new("Demo", "Core", "AssemblyReference", "1.0.0", "token", false, "High")],
            []);

        var md = new ReportGenerator().GenerateMarkdown(run, [], graph, []);
        Assert.Contains("```mermaid", md);
        Assert.Contains("flowchart LR", md);
        Assert.Contains("Demo", md);
        Assert.Contains("Core", md);
    }
}
