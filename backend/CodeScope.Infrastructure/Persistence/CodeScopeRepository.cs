using CodeScope.Application.Abstractions;
using CodeScope.Application.Services;
using CodeScope.Contracts.V1;
using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;
using CodeScope.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CodeScope.Infrastructure.Persistence;

public sealed class CodeScopeRepository(CodeScopeDbContext db) : ICodeScopeRepository
{
    public async Task<IReadOnlyList<WorkspaceDto>> GetWorkspacesAsync(CancellationToken ct = default)
    {
        return await db.Workspaces
            .AsNoTracking()
            .OrderByDescending(w => w.CreatedAt)
            .Select(w => new WorkspaceDto(
                w.Id, w.Name, w.Description, w.OwnerId,
                w.Projects.Count, w.CreatedAt, w.UpdatedAt))
            .ToListAsync(ct);
    }

    public async Task<WorkspaceDto> CreateWorkspaceAsync(CreateWorkspaceRequest request, CancellationToken ct = default)
    {
        var workspace = new Workspace
        {
            Name = request.Name.Trim(),
            Description = request.Description?.Trim() ?? string.Empty
        };
        db.Workspaces.Add(workspace);
        db.AuditEvents.Add(new AuditEvent
        {
            Action = "workspace.created",
            Target = workspace.Id.ToString(),
            Context = workspace.Name
        });
        await db.SaveChangesAsync(ct);
        return new WorkspaceDto(workspace.Id, workspace.Name, workspace.Description, workspace.OwnerId, 0, workspace.CreatedAt, workspace.UpdatedAt);
    }

    public async Task<IReadOnlyList<ProjectDto>> GetProjectsAsync(Guid? workspaceId = null, CancellationToken ct = default)
    {
        var query = db.Projects.AsNoTracking();
        if (workspaceId.HasValue)
            query = query.Where(p => p.WorkspaceId == workspaceId.Value);

        return await query
            .OrderByDescending(p => p.CreatedAt)
            .Select(p => new ProjectDto(
                p.Id, p.WorkspaceId, p.Name, p.Description, p.Tags, p.RetentionDays,
                p.Artifacts.Count, p.AnalysisRuns.Count, p.CreatedAt, p.UpdatedAt))
            .ToListAsync(ct);
    }

    public async Task<ProjectDto?> GetProjectAsync(Guid projectId, CancellationToken ct = default)
    {
        return await db.Projects
            .AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new ProjectDto(
                p.Id, p.WorkspaceId, p.Name, p.Description, p.Tags, p.RetentionDays,
                p.Artifacts.Count, p.AnalysisRuns.Count, p.CreatedAt, p.UpdatedAt))
            .FirstOrDefaultAsync(ct);
    }

    public async Task<ProjectDto> CreateProjectAsync(CreateProjectRequest request, CancellationToken ct = default)
    {
        var project = new Project
        {
            WorkspaceId = request.WorkspaceId,
            Name = request.Name.Trim(),
            Description = request.Description?.Trim() ?? string.Empty,
            Tags = request.Tags?.Trim() ?? string.Empty,
            RetentionDays = request.RetentionDays > 0 ? request.RetentionDays : 90
        };
        db.Projects.Add(project);
        db.AuditEvents.Add(new AuditEvent
        {
            Action = "project.created",
            Target = project.Id.ToString(),
            Context = project.Name
        });
        await db.SaveChangesAsync(ct);
        return new ProjectDto(project.Id, project.WorkspaceId, project.Name, project.Description,
            project.Tags, project.RetentionDays, 0, 0, project.CreatedAt, project.UpdatedAt);
    }

    public async Task<bool> DeleteProjectAsync(Guid projectId, CancellationToken ct = default)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null) return false;
        db.Projects.Remove(project);
        db.AuditEvents.Add(new AuditEvent
        {
            Action = "project.deleted",
            Target = project.Id.ToString(),
            Context = project.Name
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<ArtifactDto> AddArtifactAsync(Artifact artifact, CancellationToken ct = default)
    {
        db.Artifacts.Add(artifact);
        db.AuditEvents.Add(new AuditEvent
        {
            Action = "artifact.uploaded",
            Target = artifact.Id.ToString(),
            Context = $"{artifact.FileName} ({artifact.Sha256Hash[..Math.Min(12, artifact.Sha256Hash.Length)]})"
        });
        await db.SaveChangesAsync(ct);
        return MapArtifact(artifact);
    }

    public Task<Artifact?> GetArtifactEntityAsync(Guid artifactId, CancellationToken ct = default) =>
        db.Artifacts.FirstOrDefaultAsync(a => a.Id == artifactId, ct);

    public async Task<ArtifactDto?> FindArtifactByHashAsync(Guid projectId, string sha256Hash, CancellationToken ct = default)
    {
        var existing = await db.Artifacts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.ProjectId == projectId && a.Sha256Hash == sha256Hash, ct);
        return existing is null ? null : MapArtifact(existing);
    }

    public async Task<IReadOnlyList<ArtifactDto>> GetProjectArtifactsAsync(Guid projectId, CancellationToken ct = default)
    {
        var items = await db.Artifacts.AsNoTracking()
            .Where(a => a.ProjectId == projectId)
            .OrderByDescending(a => a.UploadedAt)
            .ToListAsync(ct);
        return items.Select(MapArtifact).ToList();
    }

    public async Task<string?> DeleteArtifactAsync(Guid artifactId, CancellationToken ct = default)
    {
        var artifact = await db.Artifacts.FirstOrDefaultAsync(a => a.Id == artifactId, ct);
        if (artifact is null) return null;
        var storageKey = artifact.StorageKey;
        var runs = await db.AnalysisRuns.Where(r => r.ArtifactId == artifactId).ToListAsync(ct);
        db.AnalysisRuns.RemoveRange(runs);
        db.Artifacts.Remove(artifact);
        db.AuditEvents.Add(new AuditEvent { Action = "artifact.deleted", Target = artifactId.ToString(), Context = artifact.FileName });
        await db.SaveChangesAsync(ct);
        return storageKey;
    }

    public async Task<AnalysisRunDto> CreateAnalysisRunAsync(Guid projectId, Guid artifactId, string engineProfile, CancellationToken ct = default)
    {
        var run = new AnalysisRun
        {
            ProjectId = projectId,
            ArtifactId = artifactId,
            EngineProfile = string.IsNullOrWhiteSpace(engineProfile) ? "full" : engineProfile,
            State = AnalysisRunState.Queued,
            Stages =
            [
                new AnalysisStage { StageKey = "intake", DisplayName = "Intake & Classification", State = AnalysisStageState.Pending },
                new AnalysisStage { StageKey = "extract", DisplayName = "Safe Extraction", State = AnalysisStageState.Pending },
                new AnalysisStage { StageKey = "metadata", DisplayName = "Metadata Analysis", State = AnalysisStageState.Pending },
                new AnalysisStage { StageKey = "source", DisplayName = "Roslyn Source Analysis", State = AnalysisStageState.Pending },
                new AnalysisStage { StageKey = "rules", DisplayName = "Static Rules & Metrics", State = AnalysisStageState.Pending },
                new AnalysisStage { StageKey = "persist", DisplayName = "Persist Snapshot", State = AnalysisStageState.Pending }
            ]
        };

        db.AnalysisRuns.Add(run);
        await db.SaveChangesAsync(ct);
        return (await GetAnalysisRunAsync(run.Id, ct))!;
    }

    public async Task<AnalysisRunDto?> GetAnalysisRunAsync(Guid runId, CancellationToken ct = default)
    {
        var run = await db.AnalysisRuns.AsNoTracking()
            .Include(r => r.Artifact)
            .Include(r => r.Stages)
            .Include(r => r.Metrics)
            .FirstOrDefaultAsync(r => r.Id == runId, ct);

        return run is null ? null : MapRun(run);
    }

    public async Task<IReadOnlyList<AnalysisRunDto>> GetAnalysisRunsAsync(Guid? projectId = null, CancellationToken ct = default)
    {
        var query = db.AnalysisRuns.AsNoTracking()
            .Include(r => r.Artifact)
            .Include(r => r.Stages)
            .Include(r => r.Metrics)
            .AsQueryable();

        if (projectId.HasValue)
            query = query.Where(r => r.ProjectId == projectId.Value);

        var runs = await query.OrderByDescending(r => r.CreatedAt).Take(100).ToListAsync(ct);
        return runs.Select(MapRun).ToList();
    }

    public async Task<bool> RequestCancelRunAsync(Guid runId, CancellationToken ct = default)
    {
        var run = await db.AnalysisRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return false;
        run.CancellationRequested = true;
        if (run.State == AnalysisRunState.Queued)
        {
            run.State = AnalysisRunState.Cancelled;
            run.CompletedAt = DateTimeOffset.UtcNow;
            run.Summary = "Cancelled before execution.";
        }
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> DeleteAnalysisRunAsync(Guid runId, CancellationToken ct = default)
    {
        var run = await db.AnalysisRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return false;
        db.AnalysisRuns.Remove(run);
        db.AuditEvents.Add(new AuditEvent { Action = "run.deleted", Target = runId.ToString(), Context = $"project={run.ProjectId}" });
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<RetentionSweepResultDto> RunRetentionSweepAsync(CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var projects = await db.Projects.AsNoTracking().ToListAsync(ct);
        var purged = 0;

        foreach (var project in projects)
        {
            var cutoff = now.AddDays(-Math.Max(1, project.RetentionDays));
            var staleRuns = await db.AnalysisRuns
                .Where(r => r.ProjectId == project.Id && r.CreatedAt < cutoff)
                .ToListAsync(ct);
            if (staleRuns.Count > 0)
            {
                db.AnalysisRuns.RemoveRange(staleRuns);
                purged += staleRuns.Count;
            }
        }

        db.AuditEvents.Add(new AuditEvent { Action = "retention.sweep", Target = "system", Context = $"purgedRuns={purged}" });
        await db.SaveChangesAsync(ct);
        return new RetentionSweepResultDto(purged, now);
    }

    public async Task<ModernizationAssessmentDto?> GetModernizationAssessmentAsync(Guid runId, CancellationToken ct = default)
    {
        var run = await db.AnalysisRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (run is null) return null;

        var assemblies = await db.Assemblies.AsNoTracking().Where(a => a.AnalysisRunId == runId).ToListAsync(ct);
        var findings = await db.Findings.AsNoTracking().Where(f => f.AnalysisRunId == runId).ToListAsync(ct);
        var deps = await db.Dependencies.AsNoTracking().Where(d => d.AnalysisRunId == runId).ToListAsync(ct);

        var tfm = assemblies.FirstOrDefault()?.TargetFramework ?? "unknown";
        var indicators = new List<string>();
        var recs = new List<string>();

        if (tfm.Contains(".NETFramework", StringComparison.OrdinalIgnoreCase))
        {
            indicators.Add($"Legacy target framework detected: {tfm}");
            recs.Add("Plan migration to .NET 10 LTS and SDK-style project files.");
        }
        if (deps.Any(d => d.TargetName.Equals("System.Web", StringComparison.OrdinalIgnoreCase)))
        {
            indicators.Add("References System.Web (not supported on modern .NET).");
            recs.Add("Replace System.Web dependencies with ASP.NET Core equivalents.");
        }
        if (findings.Any(f => f.RuleId is "CS0008" or "CS0009" or "CS0010"))
        {
            indicators.Add("Security/modernization pattern indicators detected (CS0008-CS0010).");
            recs.Add("Review crypto, TLS validation, and raw SQL/deserialization findings before release.");
        }
        if (findings.Any(f => f.RuleId == "CS0006"))
        {
            indicators.Add("Architecture layer boundary violation detected (CS0006).");
            recs.Add("Decouple Domain assemblies from Infrastructure, API, and ORM packages.");
        }
        if (recs.Count == 0)
        {
            recs.Add("No major legacy blockers identified from static metadata; validate runtime behavior with tests.");
        }

        var readiness = indicators.Count switch
        {
            0 => "Ready",
            1 => "ReviewRecommended",
            _ => "MigrationEffortRequired"
        };

        return new ModernizationAssessmentDto(runId, tfm, readiness, indicators, recs);
    }

    public async Task<IReadOnlyList<AssemblyDto>> GetAssembliesAsync(Guid runId, CancellationToken ct = default)
    {
        return await db.Assemblies.AsNoTracking()
            .Where(a => a.AnalysisRunId == runId)
            .Select(a => new AssemblyDto(
                a.Id, a.AnalysisRunId, a.Name, a.Version, a.Culture, a.PublicKeyToken,
                a.TargetFramework, a.ModuleName, a.RuntimeVersion, a.IsManaged, a.Classification,
                a.Types.Count))
            .ToListAsync(ct);
    }

    public async Task<PagedResult<TypeDto>> GetTypesAsync(Guid assemblyId, string? search, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 10, 200);

        var query = db.Types.AsNoTracking().Where(t => t.AssemblyId == assemblyId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(t => t.FullName.Contains(term) || t.Name.Contains(term) || t.Namespace.Contains(term));
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderBy(t => t.Namespace).ThenBy(t => t.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(t => new TypeDto(
                t.Id, t.AssemblyId, t.Namespace, t.Name, t.FullName, t.Kind, t.Visibility,
                t.MetadataToken, t.BaseType,
                string.IsNullOrEmpty(t.Interfaces) ? Array.Empty<string>() : t.Interfaces.Split(", ", StringSplitOptions.RemoveEmptyEntries),
                t.SourceLocation, t.Members.Count))
            .ToListAsync(ct);

        return new PagedResult<TypeDto>(items, total, page, pageSize);
    }

    public async Task<IReadOnlyList<MemberDto>> GetMembersAsync(Guid typeId, CancellationToken ct = default)
    {
        return await db.Members.AsNoTracking()
            .Where(m => m.TypeId == typeId)
            .OrderBy(m => m.Kind).ThenBy(m => m.Name)
            .Select(m => new MemberDto(
                m.Id, m.TypeId, m.Name, m.Kind, m.Signature, m.ReturnType, m.Visibility, m.MetadataToken, m.SourceLocation))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<SymbolSearchHitDto>> SearchSymbolsAsync(Guid runId, string query, int limit = 50, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        var term = query.Trim();
        limit = Math.Clamp(limit, 10, 200);

        var types = await db.Types.AsNoTracking()
            .Where(t => t.Assembly!.AnalysisRunId == runId &&
                        (t.Name.Contains(term) || t.FullName.Contains(term) || t.Namespace.Contains(term)))
            .Take(limit)
            .Select(t => new SymbolSearchHitDto(t.Kind, t.Name, t.FullName, t.Visibility, t.MetadataToken, t.Id, t.SourceLocation))
            .ToListAsync(ct);

        var remaining = Math.Max(0, limit - types.Count);
        if (remaining == 0) return types;

        var members = await db.Members.AsNoTracking()
            .Where(m => m.Type!.Assembly!.AnalysisRunId == runId && m.Name.Contains(term))
            .Take(remaining)
            .Select(m => new SymbolSearchHitDto(m.Kind, m.Name, $"{m.Type!.FullName}.{m.Name}", m.Visibility, m.MetadataToken, m.TypeId, m.SourceLocation))
            .ToListAsync(ct);

        return types.Concat(members).ToList();
    }

    public async Task<(AnalyzedMember Member, AnalyzedType Type, AnalyzedAssembly Assembly, Artifact Artifact)?> GetMemberForDecompileAsync(Guid memberId, CancellationToken ct = default)
    {
        var member = await db.Members.AsNoTracking()
            .Include(m => m.Type)
                .ThenInclude(t => t!.Assembly)
                    .ThenInclude(a => a!.AnalysisRun)
                        .ThenInclude(r => r!.Artifact)
            .FirstOrDefaultAsync(m => m.Id == memberId, ct);

        if (member?.Type?.Assembly?.AnalysisRun?.Artifact is null)
            return null;

        return (member, member.Type, member.Type.Assembly, member.Type.Assembly.AnalysisRun.Artifact);
    }

    public async Task<DependencyGraphDto> GetDependencyGraphAsync(Guid runId, CancellationToken ct = default)
    {
        var deps = await db.Dependencies.AsNoTracking()
            .Where(d => d.AnalysisRunId == runId)
            .ToListAsync(ct);

        var nodeMap = new Dictionary<string, DependencyNodeDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in deps)
        {
            nodeMap.TryAdd(d.SourceName, new DependencyNodeDto(d.SourceName, d.SourceName, "source"));
            nodeMap.TryAdd(d.TargetName, new DependencyNodeDto(d.TargetName, d.TargetName, d.Kind.ToString()));
        }

        var edges = deps.Select(d => new DependencyEdgeDto(
            d.SourceName, d.TargetName, d.Kind.ToString(), d.Version, d.Evidence, d.IsInferred, d.Confidence.ToString()))
            .ToList();

        var cycles = DependencyCycleDetector.FindCycles(deps);
        return new DependencyGraphDto(runId, nodeMap.Values.ToList(), edges, cycles);
    }

    public async Task<IReadOnlyList<FindingDto>> GetFindingsAsync(Guid runId, string? severity = null, CancellationToken ct = default)
    {
        var query = db.Findings.AsNoTracking().Where(f => f.AnalysisRunId == runId);
        if (!string.IsNullOrWhiteSpace(severity) && Enum.TryParse<FindingSeverity>(severity, true, out var sev))
            query = query.Where(f => f.Severity == sev);

        var items = await query.OrderByDescending(f => f.Severity).ToListAsync(ct);
        return items.Select(f => new FindingDto(
            f.Id, f.AnalysisRunId, f.RuleId, f.RuleVersion, f.Title,
            f.Severity.ToString(), f.Confidence.ToString(), f.Location,
            f.Evidence, f.Explanation, f.IsInferred, f.ReviewStatus.ToString()))
            .ToList();
    }

    public async Task<bool> UpdateFindingReviewStatusAsync(Guid findingId, string reviewStatus, CancellationToken ct = default)
    {
        if (!Enum.TryParse<FindingReviewStatus>(reviewStatus, true, out var status))
            return false;

        var finding = await db.Findings.FirstOrDefaultAsync(f => f.Id == findingId, ct);
        if (finding is null) return false;

        finding.ReviewStatus = status;
        db.AuditEvents.Add(new AuditEvent
        {
            Action = "finding.reviewed",
            Target = finding.Id.ToString(),
            Context = $"{finding.RuleId} -> {status}"
        });
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<SnapshotCompareDto?> CompareRunsAsync(Guid baseRunId, Guid targetRunId, CancellationToken ct = default)
    {
        var baseRun = await db.AnalysisRuns.AsNoTracking().Include(r => r.Artifact).FirstOrDefaultAsync(r => r.Id == baseRunId, ct);
        var targetRun = await db.AnalysisRuns.AsNoTracking().Include(r => r.Artifact).FirstOrDefaultAsync(r => r.Id == targetRunId, ct);
        if (baseRun is null || targetRun is null) return null;

        var baseAssemblies = await db.Assemblies.AsNoTracking().Where(a => a.AnalysisRunId == baseRunId)
            .Select(a => $"{a.Name} v{a.Version}").ToListAsync(ct);
        var targetAssemblies = await db.Assemblies.AsNoTracking().Where(a => a.AnalysisRunId == targetRunId)
            .Select(a => $"{a.Name} v{a.Version}").ToListAsync(ct);

        var baseTypes = await db.Types.AsNoTracking().Where(t => t.Assembly!.AnalysisRunId == baseRunId)
            .Select(t => t.FullName).ToListAsync(ct);
        var targetTypes = await db.Types.AsNoTracking().Where(t => t.Assembly!.AnalysisRunId == targetRunId)
            .Select(t => t.FullName).ToListAsync(ct);

        var baseDeps = await db.Dependencies.AsNoTracking().Where(d => d.AnalysisRunId == baseRunId)
            .Select(d => $"{d.SourceName} -> {d.TargetName} ({d.Kind})").ToListAsync(ct);
        var targetDeps = await db.Dependencies.AsNoTracking().Where(d => d.AnalysisRunId == targetRunId)
            .Select(d => $"{d.SourceName} -> {d.TargetName} ({d.Kind})").ToListAsync(ct);

        var baseFindings = await db.Findings.AsNoTracking().Where(f => f.AnalysisRunId == baseRunId)
            .Select(f => $"{f.RuleId}: {f.Title}").ToListAsync(ct);
        var targetFindings = await db.Findings.AsNoTracking().Where(f => f.AnalysisRunId == targetRunId)
            .Select(f => $"{f.RuleId}: {f.Title}").ToListAsync(ct);

        var bAsm = baseAssemblies.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tAsm = targetAssemblies.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bTyp = baseTypes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tTyp = targetTypes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bDep = baseDeps.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tDep = targetDeps.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bFnd = baseFindings.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tFnd = targetFindings.ToHashSet(StringComparer.OrdinalIgnoreCase);

        return new SnapshotCompareDto(
            baseRunId, baseRun.Artifact?.FileName ?? "base",
            targetRunId, targetRun.Artifact?.FileName ?? "target",
            tAsm.Except(bAsm, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(),
            bAsm.Except(tAsm, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(),
            tTyp.Except(bTyp, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(),
            bTyp.Except(tTyp, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(),
            tDep.Except(bDep, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(),
            bDep.Except(tDep, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(),
            tFnd.Except(bFnd, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(),
            bFnd.Except(tFnd, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(),
            "Static structural comparison only. Renamed symbols or changed runtime semantics may not be detected as equivalent.");
    }

    public async Task<ApiSurfaceDiffDto?> CompareApiSurfaceAsync(Guid baseRunId, Guid targetRunId, CancellationToken ct = default)
    {
        var baseExists = await db.AnalysisRuns.AsNoTracking().AnyAsync(r => r.Id == baseRunId, ct);
        var targetExists = await db.AnalysisRuns.AsNoTracking().AnyAsync(r => r.Id == targetRunId, ct);
        if (!baseExists || !targetExists) return null;

        var basePubTypes = await db.Types.AsNoTracking()
            .Where(t => t.Assembly!.AnalysisRunId == baseRunId && t.Visibility == "public")
            .Select(t => t.FullName).ToListAsync(ct);
        var targetPubTypes = await db.Types.AsNoTracking()
            .Where(t => t.Assembly!.AnalysisRunId == targetRunId && t.Visibility == "public")
            .Select(t => t.FullName).ToListAsync(ct);

        var basePubMembers = await db.Members.AsNoTracking()
            .Where(m => m.Type!.Assembly!.AnalysisRunId == baseRunId && m.Type.Visibility == "public" && m.Visibility == "public")
            .Select(m => $"{m.Type!.FullName}.{m.Name} ({m.Kind})").ToListAsync(ct);
        var targetPubMembers = await db.Members.AsNoTracking()
            .Where(m => m.Type!.Assembly!.AnalysisRunId == targetRunId && m.Type.Visibility == "public" && m.Visibility == "public")
            .Select(m => $"{m.Type!.FullName}.{m.Name} ({m.Kind})").ToListAsync(ct);

        var bt = basePubTypes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tt = targetPubTypes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bm = basePubMembers.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var tm = targetPubMembers.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var removedTypes = bt.Except(tt, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var addedTypes = tt.Except(bt, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var removedMembers = bm.Except(tm, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var addedMembers = tm.Except(bm, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();

        var breaking = removedTypes.Count > 0 || removedMembers.Count > 0;
        var summary = breaking
            ? $"Potential breaking API changes: {removedTypes.Count} public type(s) and {removedMembers.Count} public member(s) removed."
            : $"No removed public API symbols detected (+{addedTypes.Count} type(s), +{addedMembers.Count} member(s)).";

        return new ApiSurfaceDiffDto(baseRunId, targetRunId, breaking, addedTypes, removedTypes, addedMembers, removedMembers, summary);
    }

    public async Task<ReportDto> SaveReportAsync(Report report, CancellationToken ct = default)
    {
        db.Reports.Add(report);
        await db.SaveChangesAsync(ct);
        return MapReport(report);
    }

    public Task<Report?> GetReportEntityAsync(Guid reportId, CancellationToken ct = default) =>
        db.Reports.FirstOrDefaultAsync(r => r.Id == reportId, ct);

    public async Task<IReadOnlyList<ReportDto>> GetReportsAsync(Guid? runId = null, CancellationToken ct = default)
    {
        var query = db.Reports.AsNoTracking();
        if (runId.HasValue)
            query = query.Where(r => r.AnalysisRunId == runId.Value);
        var items = await query.OrderByDescending(r => r.CreatedAt).ToListAsync(ct);
        return items.Select(MapReport).ToList();
    }

    public async Task<bool> CheckDatabaseHealthAsync(CancellationToken ct = default)
    {
        try
        {
            return await db.Database.CanConnectAsync(ct);
        }
        catch
        {
            return false;
        }
    }

    public async Task<Guid?> ClaimNextQueuedRunAsync(CancellationToken ct = default)
    {
        var run = await db.AnalysisRuns
            .Where(r => r.State == AnalysisRunState.Queued && !r.CancellationRequested)
            .OrderBy(r => r.CreatedAt)
            .FirstOrDefaultAsync(ct);
        return run?.Id;
    }

    public async Task<IReadOnlyList<AuditEventDto>> GetAuditEventsAsync(int limit = 100, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 10, 500);
        return await db.AuditEvents.AsNoTracking()
            .OrderByDescending(e => e.Timestamp)
            .Take(limit)
            .Select(e => new AuditEventDto(e.Id, e.Actor, e.Action, e.Target, e.Context, e.Timestamp))
            .ToListAsync(ct);
    }

    private static ArtifactDto MapArtifact(Artifact a) => new(
        a.Id, a.ProjectId, a.FileName, a.Sha256Hash, a.SizeBytes, a.ContentType, a.Classification.ToString(), a.UploadedAt);

    private static AnalysisRunDto MapRun(AnalysisRun r) => new(
        r.Id, r.ProjectId, r.ArtifactId,
        r.Artifact?.FileName ?? "unknown",
        r.Artifact?.Sha256Hash ?? string.Empty,
        r.State.ToString(), r.EngineProfile, r.EngineVersion,
        r.Summary, r.ErrorMessage, r.CreatedAt, r.StartedAt, r.CompletedAt,
        r.Stages.OrderBy(s => s.StageKey switch
        {
            "intake" => 1,
            "extract" => 2,
            "metadata" => 3,
            "source" => 4,
            "rules" => 5,
            "persist" => 6,
            _ => 99
        }).Select(s => new AnalysisStageDto(
            s.Id, s.StageKey, s.DisplayName, s.State.ToString(), s.ProgressPercent,
            s.AnalyzerId, s.AnalyzerVersion, s.Diagnostics, s.StartedAt, s.CompletedAt)).ToList(),
        r.Metrics.ToDictionary(m => m.Key, m => m.Value));

    private static ReportDto MapReport(Report r) => new(
        r.Id, r.AnalysisRunId, r.Format.ToString(), r.Status.ToString(),
        r.Checksum, r.CreatedAt, $"/api/v1/reports/{r.Id}/download");
}
