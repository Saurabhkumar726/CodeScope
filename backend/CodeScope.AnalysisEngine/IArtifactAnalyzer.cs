using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;

namespace CodeScope.AnalysisEngine;

public interface IArtifactAnalyzer
{
    string AnalyzerId { get; }
    string Version { get; }
    Task<AnalyzerResult> AnalyzeAsync(
        AnalysisContext context,
        CancellationToken cancellationToken);
}

public sealed class AnalysisContext
{
    public required Guid AnalysisRunId { get; init; }
    public required string ArtifactPath { get; init; }
    public required string OriginalFileName { get; init; }
    public required string ArtifactHash { get; init; }
    public required ArtifactClassification Classification { get; init; }
    public required string WorkingDirectory { get; init; }
    public string EngineProfile { get; init; } = "full";
    public List<AnalyzedAssembly> Assemblies { get; } = [];
    public List<DependencyRecord> Dependencies { get; } = [];
    public List<Finding> Findings { get; } = [];
    public List<MetricRecord> Metrics { get; } = [];
    public Dictionary<string, object> SharedState { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class AnalyzerResult
{
    public bool Succeeded { get; init; } = true;
    public bool Skipped { get; init; }
    public bool HasWarnings { get; init; }
    public string Summary { get; init; } = string.Empty;
    public List<string> Diagnostics { get; init; } = [];
    public List<AnalyzedAssembly> Assemblies { get; init; } = [];
    public List<DependencyRecord> Dependencies { get; init; } = [];
    public List<Finding> Findings { get; init; } = [];
    public List<MetricRecord> Metrics { get; init; } = [];

    public static AnalyzerResult Skip(string reason) => new()
    {
        Succeeded = true,
        Skipped = true,
        Summary = reason,
        Diagnostics = [reason]
    };

    public static AnalyzerResult Fail(string error) => new()
    {
        Succeeded = false,
        HasWarnings = true,
        Summary = error,
        Diagnostics = [error]
    };
}
