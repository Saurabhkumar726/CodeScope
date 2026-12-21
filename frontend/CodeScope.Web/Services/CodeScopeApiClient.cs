using System.Net.Http.Headers;
using System.Net.Http.Json;
using CodeScope.Contracts.V1;

namespace CodeScope.Web.Services;

public sealed class CodeScopeApiClient(HttpClient http)
{
    public string BaseUrl => http.BaseAddress?.ToString().TrimEnd('/') ?? string.Empty;

    public void SetBearerToken(string? token)
    {
        http.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token);
    }

    public async Task<SystemHealthDto?> GetHealthAsync()
    {
        try
        {
            return await http.GetFromJsonAsync<SystemHealthDto>("/health/ready");
        }
        catch
        {
            return null;
        }
    }

    public async Task<IReadOnlyList<WorkspaceDto>> GetWorkspacesAsync() =>
        await http.GetFromJsonAsync<List<WorkspaceDto>>("/api/v1/workspaces") ?? [];

    public async Task<WorkspaceDto?> CreateWorkspaceAsync(string name, string description)
    {
        var resp = await http.PostAsJsonAsync("/api/v1/workspaces", new CreateWorkspaceRequest(name, description));
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<WorkspaceDto>();
    }

    public async Task<IReadOnlyList<ProjectDto>> GetProjectsAsync(Guid? workspaceId = null)
    {
        var url = workspaceId.HasValue ? $"/api/v1/projects?workspaceId={workspaceId}" : "/api/v1/projects";
        return await http.GetFromJsonAsync<List<ProjectDto>>(url) ?? [];
    }

    public async Task<ProjectDto?> CreateProjectAsync(Guid workspaceId, string name, string description, string? tags = null)
    {
        var resp = await http.PostAsJsonAsync("/api/v1/projects", new CreateProjectRequest(workspaceId, name, description, tags));
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<ProjectDto>();
    }

    public async Task<bool> DeleteProjectAsync(Guid projectId)
    {
        var resp = await http.DeleteAsync($"/api/v1/projects/{projectId}");
        return resp.IsSuccessStatusCode;
    }

    public async Task<IReadOnlyList<ArtifactDto>> GetArtifactsAsync(Guid projectId) =>
        await http.GetFromJsonAsync<List<ArtifactDto>>($"/api/v1/projects/{projectId}/artifacts") ?? [];

    public async Task<ArtifactDto> UploadArtifactAsync(Guid projectId, string fileName, Stream stream, string contentType)
    {
        using var form = new MultipartFormDataContent();
        using var content = new StreamContent(stream);
        content.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);
        form.Add(content, "file", fileName);

        var resp = await http.PostAsync($"/api/v1/projects/{projectId}/artifacts", form);
        if (!resp.IsSuccessStatusCode)
        {
            var err = await resp.Content.ReadAsStringAsync();
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(err) ? $"Upload failed ({resp.StatusCode})" : err);
        }
        return (await resp.Content.ReadFromJsonAsync<ArtifactDto>())!;
    }

    public async Task<AnalysisRunDto> StartAnalysisAsync(Guid projectId, Guid artifactId, string profile = "full")
    {
        var resp = await http.PostAsJsonAsync($"/api/v1/projects/{projectId}/analysis-runs",
            new StartAnalysisRunRequest(artifactId, profile));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<AnalysisRunDto>())!;
    }

    public async Task<IReadOnlyList<AnalysisRunDto>> GetRunsAsync(Guid? projectId = null)
    {
        var url = projectId.HasValue ? $"/api/v1/analysis-runs?projectId={projectId}" : "/api/v1/analysis-runs";
        return await http.GetFromJsonAsync<List<AnalysisRunDto>>(url) ?? [];
    }

    public async Task<AnalysisRunDto?> GetRunAsync(Guid runId) =>
        await http.GetFromJsonAsync<AnalysisRunDto>($"/api/v1/analysis-runs/{runId}");

    public async Task<bool> CancelRunAsync(Guid runId)
    {
        var resp = await http.PostAsync($"/api/v1/analysis-runs/{runId}/cancel", null);
        return resp.IsSuccessStatusCode;
    }

    public async Task<IReadOnlyList<AssemblyDto>> GetAssembliesAsync(Guid runId) =>
        await http.GetFromJsonAsync<List<AssemblyDto>>($"/api/v1/analysis-runs/{runId}/assemblies") ?? [];

    public async Task<PagedResult<TypeDto>> GetTypesAsync(Guid assemblyId, string? search = null, int page = 1, int pageSize = 50)
    {
        var q = string.IsNullOrWhiteSpace(search) ? "" : $"&search={Uri.EscapeDataString(search)}";
        return await http.GetFromJsonAsync<PagedResult<TypeDto>>($"/api/v1/assemblies/{assemblyId}/types?page={page}&pageSize={pageSize}{q}")
               ?? new PagedResult<TypeDto>([], 0, page, pageSize);
    }

    public async Task<IReadOnlyList<MemberDto>> GetMembersAsync(Guid typeId) =>
        await http.GetFromJsonAsync<List<MemberDto>>($"/api/v1/types/{typeId}/members") ?? [];

    public async Task<DecompileResultDto?> DecompileMemberAsync(Guid memberId) =>
        await http.GetFromJsonAsync<DecompileResultDto>($"/api/v1/members/{memberId}/decompile");

    public async Task<DecompileResultDto?> DisassembleMemberIlAsync(Guid memberId) =>
        await http.GetFromJsonAsync<DecompileResultDto>($"/api/v1/members/{memberId}/il");

    public async Task<DependencyGraphDto?> GetDependenciesAsync(Guid runId) =>
        await http.GetFromJsonAsync<DependencyGraphDto>($"/api/v1/analysis-runs/{runId}/dependencies");

    public async Task<IReadOnlyList<FindingDto>> GetFindingsAsync(Guid runId) =>
        await http.GetFromJsonAsync<List<FindingDto>>($"/api/v1/analysis-runs/{runId}/findings") ?? [];

    public async Task<bool> UpdateFindingReviewAsync(Guid findingId, string reviewStatus)
    {
        var resp = await http.PatchAsJsonAsync($"/api/v1/findings/{findingId}/review",
            new UpdateFindingReviewRequest(reviewStatus));
        return resp.IsSuccessStatusCode;
    }

    public async Task<ReportDto> GenerateReportAsync(Guid runId, string format)
    {
        var resp = await http.PostAsJsonAsync($"/api/v1/analysis-runs/{runId}/reports", new GenerateReportRequest(format));
        resp.EnsureSuccessStatusCode();
        return (await resp.Content.ReadFromJsonAsync<ReportDto>())!;
    }

    public async Task<IReadOnlyList<ReportDto>> GetReportsAsync(Guid? runId = null)
    {
        var url = runId.HasValue ? $"/api/v1/reports?runId={runId}" : "/api/v1/reports";
        return await http.GetFromJsonAsync<List<ReportDto>>(url) ?? [];
    }

    public async Task<SnapshotCompareDto?> CompareRunsAsync(Guid baseRunId, Guid targetRunId) =>
        await http.GetFromJsonAsync<SnapshotCompareDto>($"/api/v1/analysis-runs/compare?baseRunId={baseRunId}&targetRunId={targetRunId}");

    public async Task<IReadOnlyList<AuditEventDto>> GetAuditEventsAsync(int limit = 100) =>
        await http.GetFromJsonAsync<List<AuditEventDto>>($"/api/v1/audit-events?limit={limit}") ?? [];

    public async Task<IReadOnlyList<SymbolSearchHitDto>> SearchSymbolsAsync(Guid runId, string query, int limit = 50) =>
        await http.GetFromJsonAsync<List<SymbolSearchHitDto>>($"/api/v1/analysis-runs/{runId}/search?q={Uri.EscapeDataString(query)}&limit={limit}") ?? [];

    public async Task<ApiSurfaceDiffDto?> GetApiSurfaceDiffAsync(Guid baseRunId, Guid targetRunId) =>
        await http.GetFromJsonAsync<ApiSurfaceDiffDto>($"/api/v1/analysis-runs/api-diff?baseRunId={baseRunId}&targetRunId={targetRunId}");

    public async Task<IReadOnlyList<SourceFileEntryDto>> GetSourceFilesAsync(Guid runId) =>
        await http.GetFromJsonAsync<List<SourceFileEntryDto>>($"/api/v1/analysis-runs/{runId}/source-files") ?? [];

    public async Task<SourceFileContentDto?> GetSourceContentAsync(Guid runId, string file) =>
        await http.GetFromJsonAsync<SourceFileContentDto>($"/api/v1/analysis-runs/{runId}/source-content?file={Uri.EscapeDataString(file)}");

    public async Task<AuthStatusDto?> GetAuthStatusAsync() =>
        await http.GetFromJsonAsync<AuthStatusDto>("/api/v1/auth/status");

    public async Task<AuthResponseDto?> RegisterAsync(string username, string password, string displayName)
    {
        var resp = await http.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(username, password, displayName));
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException(await resp.Content.ReadAsStringAsync());
        return await resp.Content.ReadFromJsonAsync<AuthResponseDto>();
    }

    public async Task<AuthResponseDto?> LoginAsync(string username, string password)
    {
        var resp = await http.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, password));
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException("Invalid username or password.");
        return await resp.Content.ReadFromJsonAsync<AuthResponseDto>();
    }

    public async Task<AuthUserDto?> GetCurrentUserAsync()
    {
        try { return await http.GetFromJsonAsync<AuthUserDto>("/api/v1/auth/me"); }
        catch { return null; }
    }

    public async Task<bool> DeleteArtifactAsync(Guid artifactId) =>
        (await http.DeleteAsync($"/api/v1/artifacts/{artifactId}")).IsSuccessStatusCode;

    public async Task<bool> DeleteRunAsync(Guid runId) =>
        (await http.DeleteAsync($"/api/v1/analysis-runs/{runId}")).IsSuccessStatusCode;

    public async Task<RetentionSweepResultDto?> RunRetentionSweepAsync()
    {
        var resp = await http.PostAsync("/api/v1/ops/retention-sweep", null);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<RetentionSweepResultDto>();
    }

    public async Task<ModernizationAssessmentDto?> GetModernizationAsync(Guid runId)
    {
        try { return await http.GetFromJsonAsync<ModernizationAssessmentDto>($"/api/v1/analysis-runs/{runId}/modernization"); }
        catch { return null; }
    }

    public async Task<IReadOnlyList<ConfigKeyEntryDto>> GetConfigInventoryAsync(Guid runId)
    {
        try { return await http.GetFromJsonAsync<List<ConfigKeyEntryDto>>($"/api/v1/analysis-runs/{runId}/config-inventory") ?? []; }
        catch { return []; }
    }

    public async Task<IReadOnlyList<AuthUserDto>> GetUsersAsync()
    {
        try { return await http.GetFromJsonAsync<List<AuthUserDto>>("/api/v1/auth/users") ?? []; }
        catch { return []; }
    }

    public async Task<bool> UpdateUserRoleAsync(Guid userId, string role) =>
        (await http.PatchAsJsonAsync($"/api/v1/auth/users/{userId}/role", new UpdateUserRoleRequest(role))).IsSuccessStatusCode;
}
