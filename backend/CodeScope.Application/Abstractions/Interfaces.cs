using CodeScope.Contracts.V1;
using CodeScope.Domain.Enums;

namespace CodeScope.Application.Abstractions;

public interface IArtifactStorage
{
    Task<string> SaveAsync(string storageKey, Stream content, CancellationToken cancellationToken = default);
    Task<Stream> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default);
    Task<bool> ExistsAsync(string storageKey, CancellationToken cancellationToken = default);
    Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default);
}

public interface IArtifactIntakeService
{
    Task<IntakeValidationResult> ValidateAndHashAsync(
        string fileName,
        Stream content,
        CancellationToken cancellationToken = default);
}

public sealed record IntakeValidationResult(
    bool IsValid,
    string? ErrorMessage,
    string Sha256Hash,
    long SizeBytes,
    ArtifactClassification Classification,
    string SafeFileName);

public interface IAnalysisJobDispatcher
{
    ValueTask EnqueueAsync(Guid analysisRunId, CancellationToken cancellationToken = default);
}

public interface IReportGenerator
{
    string GenerateJson(AnalysisRunDto run, IReadOnlyList<AssemblyDto> assemblies,
        DependencyGraphDto graph, IReadOnlyList<FindingDto> findings);

    string GenerateHtml(AnalysisRunDto run, IReadOnlyList<AssemblyDto> assemblies,
        DependencyGraphDto graph, IReadOnlyList<FindingDto> findings);

    string GenerateSarif(AnalysisRunDto run, IReadOnlyList<FindingDto> findings);

    string GenerateCycloneDxSbom(AnalysisRunDto run, IReadOnlyList<AssemblyDto> assemblies,
        DependencyGraphDto graph);

    string GenerateMarkdown(AnalysisRunDto run, IReadOnlyList<AssemblyDto> assemblies,
        DependencyGraphDto graph, IReadOnlyList<FindingDto> findings);
}
