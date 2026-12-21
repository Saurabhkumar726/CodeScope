using CodeScope.Contracts.V1;
using CodeScope.Domain.Entities;

namespace CodeScope.Application.Abstractions;

public interface ICodeScopeRepository
{
    Task<IReadOnlyList<WorkspaceDto>> GetWorkspacesAsync(CancellationToken ct = default);
    Task<WorkspaceDto> CreateWorkspaceAsync(CreateWorkspaceRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<ProjectDto>> GetProjectsAsync(Guid? workspaceId = null, CancellationToken ct = default);
    Task<ProjectDto?> GetProjectAsync(Guid projectId, CancellationToken ct = default);
    Task<ProjectDto> CreateProjectAsync(CreateProjectRequest request, CancellationToken ct = default);
    Task<bool> DeleteProjectAsync(Guid projectId, CancellationToken ct = default);

    Task<ArtifactDto> AddArtifactAsync(Artifact artifact, CancellationToken ct = default);
    Task<Artifact?> GetArtifactEntityAsync(Guid artifactId, CancellationToken ct = default);
    Task<ArtifactDto?> FindArtifactByHashAsync(Guid projectId, string sha256Hash, CancellationToken ct = default);
    Task<IReadOnlyList<ArtifactDto>> GetProjectArtifactsAsync(Guid projectId, CancellationToken ct = default);
    Task<string?> DeleteArtifactAsync(Guid artifactId, CancellationToken ct = default);

    Task<AnalysisRunDto> CreateAnalysisRunAsync(Guid projectId, Guid artifactId, string engineProfile, CancellationToken ct = default);
    Task<AnalysisRunDto?> GetAnalysisRunAsync(Guid runId, CancellationToken ct = default);
    Task<IReadOnlyList<AnalysisRunDto>> GetAnalysisRunsAsync(Guid? projectId = null, CancellationToken ct = default);
    Task<bool> RequestCancelRunAsync(Guid runId, CancellationToken ct = default);
    Task<bool> DeleteAnalysisRunAsync(Guid runId, CancellationToken ct = default);
    Task<RetentionSweepResultDto> RunRetentionSweepAsync(CancellationToken ct = default);
    Task<ModernizationAssessmentDto?> GetModernizationAssessmentAsync(Guid runId, CancellationToken ct = default);

    Task<IReadOnlyList<AssemblyDto>> GetAssembliesAsync(Guid runId, CancellationToken ct = default);
    Task<PagedResult<TypeDto>> GetTypesAsync(Guid assemblyId, string? search, int page, int pageSize, CancellationToken ct = default);
    Task<IReadOnlyList<MemberDto>> GetMembersAsync(Guid typeId, CancellationToken ct = default);
    Task<IReadOnlyList<SymbolSearchHitDto>> SearchSymbolsAsync(Guid runId, string query, int limit = 50, CancellationToken ct = default);
    Task<(AnalyzedMember Member, AnalyzedType Type, AnalyzedAssembly Assembly, Artifact Artifact)?> GetMemberForDecompileAsync(Guid memberId, CancellationToken ct = default);

    Task<DependencyGraphDto> GetDependencyGraphAsync(Guid runId, CancellationToken ct = default);
    Task<IReadOnlyList<FindingDto>> GetFindingsAsync(Guid runId, string? severity = null, CancellationToken ct = default);
    Task<bool> UpdateFindingReviewStatusAsync(Guid findingId, string reviewStatus, CancellationToken ct = default);
    Task<SnapshotCompareDto?> CompareRunsAsync(Guid baseRunId, Guid targetRunId, CancellationToken ct = default);
    Task<ApiSurfaceDiffDto?> CompareApiSurfaceAsync(Guid baseRunId, Guid targetRunId, CancellationToken ct = default);

    Task<ReportDto> SaveReportAsync(Report report, CancellationToken ct = default);
    Task<Report?> GetReportEntityAsync(Guid reportId, CancellationToken ct = default);
    Task<IReadOnlyList<ReportDto>> GetReportsAsync(Guid? runId = null, CancellationToken ct = default);
    Task<bool> CheckDatabaseHealthAsync(CancellationToken ct = default);
    Task<Guid?> ClaimNextQueuedRunAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AuditEventDto>> GetAuditEventsAsync(int limit = 100, CancellationToken ct = default);
}
