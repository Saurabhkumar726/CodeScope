using CodeScope.Domain.Enums;

namespace CodeScope.Domain.Entities;

public sealed class Workspace
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string OwnerId { get; set; } = "local-admin";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<Project> Projects { get; set; } = new List<Project>();
    public ICollection<WorkspaceMember> Members { get; set; } = new List<WorkspaceMember>();
}

public sealed class WorkspaceMember
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public WorkspaceRole Role { get; set; } = WorkspaceRole.Analyst;
    public DateTimeOffset JoinedAt { get; set; } = DateTimeOffset.UtcNow;

    public Workspace? Workspace { get; set; }
}

public sealed class Project
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid WorkspaceId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Tags { get; set; } = string.Empty;
    public int RetentionDays { get; set; } = 90;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Workspace? Workspace { get; set; }
    public ICollection<Artifact> Artifacts { get; set; } = new List<Artifact>();
    public ICollection<AnalysisRun> AnalysisRuns { get; set; } = new List<AnalysisRun>();
}

public sealed class Artifact
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string Sha256Hash { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string ContentType { get; set; } = "application/octet-stream";
    public ArtifactClassification Classification { get; set; } = ArtifactClassification.Unknown;
    public string StorageKey { get; set; } = string.Empty;
    public DateTimeOffset UploadedAt { get; set; } = DateTimeOffset.UtcNow;

    public Project? Project { get; set; }
    public ICollection<AnalysisRun> AnalysisRuns { get; set; } = new List<AnalysisRun>();
}

public sealed class AnalysisRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Guid ArtifactId { get; set; }
    public AnalysisRunState State { get; set; } = AnalysisRunState.Queued;
    public string EngineProfile { get; set; } = "full";
    public string EngineVersion { get; set; } = "0.1.0";
    public string Summary { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
    public bool CancellationRequested { get; set; }
    public int RetryCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    public Project? Project { get; set; }
    public Artifact? Artifact { get; set; }
    public ICollection<AnalysisStage> Stages { get; set; } = new List<AnalysisStage>();
    public ICollection<AnalyzedAssembly> Assemblies { get; set; } = new List<AnalyzedAssembly>();
    public ICollection<DependencyRecord> Dependencies { get; set; } = new List<DependencyRecord>();
    public ICollection<Finding> Findings { get; set; } = new List<Finding>();
    public ICollection<MetricRecord> Metrics { get; set; } = new List<MetricRecord>();
    public ICollection<Report> Reports { get; set; } = new List<Report>();
}

public sealed class AnalysisStage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AnalysisRunId { get; set; }
    public string StageKey { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public AnalysisStageState State { get; set; } = AnalysisStageState.Pending;
    public int ProgressPercent { get; set; }
    public string AnalyzerId { get; set; } = string.Empty;
    public string AnalyzerVersion { get; set; } = string.Empty;
    public string Diagnostics { get; set; } = string.Empty;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    public AnalysisRun? AnalysisRun { get; set; }
}

public sealed class AnalyzedAssembly
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AnalysisRunId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Culture { get; set; } = "neutral";
    public string PublicKeyToken { get; set; } = string.Empty;
    public string TargetFramework { get; set; } = string.Empty;
    public string ModuleName { get; set; } = string.Empty;
    public string RuntimeVersion { get; set; } = string.Empty;
    public bool IsManaged { get; set; } = true;
    public string Classification { get; set; } = "managed-dotnet-assembly";

    public AnalysisRun? AnalysisRun { get; set; }
    public ICollection<AnalyzedType> Types { get; set; } = new List<AnalyzedType>();
}

public sealed class AnalyzedType
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AssemblyId { get; set; }
    public string Namespace { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Kind { get; set; } = "class";
    public string Visibility { get; set; } = "internal";
    public string MetadataToken { get; set; } = string.Empty;
    public string BaseType { get; set; } = string.Empty;
    public string Interfaces { get; set; } = string.Empty;
    public string? SourceLocation { get; set; }

    public AnalyzedAssembly? Assembly { get; set; }
    public ICollection<AnalyzedMember> Members { get; set; } = new List<AnalyzedMember>();
}

public sealed class AnalyzedMember
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TypeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = "method";
    public string Signature { get; set; } = string.Empty;
    public string ReturnType { get; set; } = string.Empty;
    public string Visibility { get; set; } = "private";
    public string MetadataToken { get; set; } = string.Empty;
    public string? SourceLocation { get; set; }

    public AnalyzedType? Type { get; set; }
}

public sealed class DependencyRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AnalysisRunId { get; set; }
    public string SourceName { get; set; } = string.Empty;
    public string TargetName { get; set; } = string.Empty;
    public DependencyKind Kind { get; set; } = DependencyKind.AssemblyReference;
    public string Version { get; set; } = string.Empty;
    public string Evidence { get; set; } = string.Empty;
    public bool IsInferred { get; set; }
    public FindingConfidence Confidence { get; set; } = FindingConfidence.High;

    public AnalysisRun? AnalysisRun { get; set; }
}

public sealed class Finding
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AnalysisRunId { get; set; }
    public string RuleId { get; set; } = string.Empty;
    public string RuleVersion { get; set; } = "1.0.0";
    public string Title { get; set; } = string.Empty;
    public FindingSeverity Severity { get; set; } = FindingSeverity.Info;
    public FindingConfidence Confidence { get; set; } = FindingConfidence.Medium;
    public string Location { get; set; } = string.Empty;
    public string Evidence { get; set; } = string.Empty;
    public string Explanation { get; set; } = string.Empty;
    public bool IsInferred { get; set; }
    public FindingReviewStatus ReviewStatus { get; set; } = FindingReviewStatus.Open;

    public AnalysisRun? AnalysisRun { get; set; }
}

public sealed class MetricRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AnalysisRunId { get; set; }
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Scope { get; set; } = "run";
    public string AlgorithmVersion { get; set; } = "1.0.0";

    public AnalysisRun? AnalysisRun { get; set; }
}

public sealed class Report
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AnalysisRunId { get; set; }
    public ReportFormat Format { get; set; } = ReportFormat.Json;
    public string StorageKey { get; set; } = string.Empty;
    public ReportStatus Status { get; set; } = ReportStatus.Completed;
    public string Checksum { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public AnalysisRun? AnalysisRun { get; set; }
}

public sealed class AuditEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Actor { get; set; } = "system";
    public string Action { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public string Context { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class UserAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public WorkspaceRole Role { get; set; } = WorkspaceRole.Analyst;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
