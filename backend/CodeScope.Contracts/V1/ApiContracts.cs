namespace CodeScope.Contracts.V1;

public sealed record CreateWorkspaceRequest(string Name, string Description);

public sealed record WorkspaceDto(
    Guid Id,
    string Name,
    string Description,
    string OwnerId,
    int ProjectCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CreateProjectRequest(
    Guid WorkspaceId,
    string Name,
    string Description,
    string? Tags = null,
    int RetentionDays = 90);

public sealed record ProjectDto(
    Guid Id,
    Guid WorkspaceId,
    string Name,
    string Description,
    string Tags,
    int RetentionDays,
    int ArtifactCount,
    int AnalysisRunCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ArtifactDto(
    Guid Id,
    Guid ProjectId,
    string FileName,
    string Sha256Hash,
    long SizeBytes,
    string ContentType,
    string Classification,
    DateTimeOffset UploadedAt);

public sealed record StartAnalysisRunRequest(
    Guid ArtifactId,
    string EngineProfile = "full");

public sealed record AnalysisStageDto(
    Guid Id,
    string StageKey,
    string DisplayName,
    string State,
    int ProgressPercent,
    string AnalyzerId,
    string AnalyzerVersion,
    string Diagnostics,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt);

public sealed record AnalysisRunDto(
    Guid Id,
    Guid ProjectId,
    Guid ArtifactId,
    string ArtifactFileName,
    string ArtifactHash,
    string State,
    string EngineProfile,
    string EngineVersion,
    string Summary,
    string? ErrorMessage,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<AnalysisStageDto> Stages,
    IReadOnlyDictionary<string, string> Metrics);

public sealed record AssemblyDto(
    Guid Id,
    Guid AnalysisRunId,
    string Name,
    string Version,
    string Culture,
    string PublicKeyToken,
    string TargetFramework,
    string ModuleName,
    string RuntimeVersion,
    bool IsManaged,
    string Classification,
    int TypeCount);

public sealed record TypeDto(
    Guid Id,
    Guid AssemblyId,
    string Namespace,
    string Name,
    string FullName,
    string Kind,
    string Visibility,
    string MetadataToken,
    string BaseType,
    IReadOnlyList<string> Interfaces,
    string? SourceLocation,
    int MemberCount);

public sealed record MemberDto(
    Guid Id,
    Guid TypeId,
    string Name,
    string Kind,
    string Signature,
    string ReturnType,
    string Visibility,
    string MetadataToken,
    string? SourceLocation);

public sealed record DecompileResultDto(
    Guid MemberId,
    string TypeFullName,
    string MemberName,
    string Language,
    string Code,
    bool IsReconstructed,
    IReadOnlyList<string> Limitations);

public sealed record DependencyNodeDto(string Id, string Label, string Kind);

public sealed record DependencyEdgeDto(
    string Source,
    string Target,
    string Kind,
    string Version,
    string Evidence,
    bool IsInferred,
    string Confidence);

public sealed record DependencyGraphDto(
    Guid AnalysisRunId,
    IReadOnlyList<DependencyNodeDto> Nodes,
    IReadOnlyList<DependencyEdgeDto> Edges,
    IReadOnlyList<IReadOnlyList<string>> CircularChains);

public sealed record FindingDto(
    Guid Id,
    Guid AnalysisRunId,
    string RuleId,
    string RuleVersion,
    string Title,
    string Severity,
    string Confidence,
    string Location,
    string Evidence,
    string Explanation,
    bool IsInferred,
    string ReviewStatus);

public sealed record GenerateReportRequest(string Format = "json");

public sealed record ReportDto(
    Guid Id,
    Guid AnalysisRunId,
    string Format,
    string Status,
    string Checksum,
    DateTimeOffset CreatedAt,
    string DownloadUrl);

public sealed record SystemHealthDto(
    string Status,
    string Version,
    string Environment,
    string Database,
    string Worker,
    DateTimeOffset Timestamp);

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize);

public sealed record AuditEventDto(
    Guid Id,
    string Actor,
    string Action,
    string Target,
    string Context,
    DateTimeOffset Timestamp);

public sealed record UpdateFindingReviewRequest(string ReviewStatus);

public sealed record SymbolSearchHitDto(
    string Kind,
    string Name,
    string FullName,
    string Visibility,
    string Token,
    Guid TypeId,
    string? SourceLocation);
