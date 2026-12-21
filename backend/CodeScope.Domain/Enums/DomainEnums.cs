namespace CodeScope.Domain.Enums;

public enum ArtifactClassification
{
    Unknown = 0,
    ManagedPe = 1,
    NativePe = 2,
    SourceArchive = 3,
    Solution = 4,
    Project = 5,
    CSharpSource = 6,
    Unsupported = 7
}

public enum AnalysisRunState
{
    Queued = 0,
    Validating = 1,
    Analyzing = 2,
    Persisting = 3,
    Completed = 4,
    CompletedWithWarnings = 5,
    Failed = 6,
    Cancelled = 7
}

public enum AnalysisStageState
{
    Pending = 0,
    Running = 1,
    Completed = 2,
    CompletedWithWarnings = 3,
    Skipped = 4,
    Failed = 5
}

public enum DependencyKind
{
    AssemblyReference = 0,
    ProjectReference = 1,
    PackageReference = 2,
    Inheritance = 3,
    InterfaceImplementation = 4,
    CallCandidate = 5
}

public enum FindingSeverity
{
    Info = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4
}

public enum FindingConfidence
{
    Low = 0,
    Medium = 1,
    High = 2
}

public enum FindingReviewStatus
{
    Open = 0,
    Confirmed = 1,
    Dismissed = 2,
    FalsePositive = 3
}

public enum ReportFormat
{
    Json = 0,
    Html = 1,
    Sarif = 2,
    CycloneDx = 3,
    Pdf = 4,
    Markdown = 5
}

public enum ReportStatus
{
    Pending = 0,
    Completed = 1,
    Failed = 2
}

public enum WorkspaceRole
{
    Viewer = 0,
    Analyst = 1,
    Admin = 2,
    Owner = 3
}
