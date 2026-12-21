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

public sealed record ApiSurfaceDiffDto(
    Guid BaseRunId,
    Guid TargetRunId,
    bool HasBreakingChanges,
    IReadOnlyList<string> AddedPublicTypes,
    IReadOnlyList<string> RemovedPublicTypes,
    IReadOnlyList<string> AddedPublicMembers,
    IReadOnlyList<string> RemovedPublicMembers,
    string Summary);

public sealed record SourceFileEntryDto(string Path, long SizeBytes);

public sealed record SourceFileContentDto(string Path, string Language, string Content, bool Truncated);

public sealed record RegisterRequest(string Username, string Password, string DisplayName);

public sealed record LoginRequest(string Username, string Password);

public sealed record AuthUserDto(Guid Id, string Username, string DisplayName, string Role);

public sealed record AuthResponseDto(string Token, AuthUserDto User);

public sealed record AuthStatusDto(bool AuthRequired, int UserCount, bool HasAdmin);
