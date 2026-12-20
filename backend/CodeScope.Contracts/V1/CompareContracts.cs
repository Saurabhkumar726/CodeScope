namespace CodeScope.Contracts.V1;

public sealed record SnapshotCompareDto(
    Guid BaseRunId,
    string BaseArtifactName,
    Guid TargetRunId,
    string TargetArtifactName,
    IReadOnlyList<string> AddedAssemblies,
    IReadOnlyList<string> RemovedAssemblies,
    IReadOnlyList<string> AddedTypes,
    IReadOnlyList<string> RemovedTypes,
    IReadOnlyList<string> AddedDependencies,
    IReadOnlyList<string> RemovedDependencies,
    IReadOnlyList<string> NewFindings,
    IReadOnlyList<string> ResolvedFindings,
    string Disclaimer);
