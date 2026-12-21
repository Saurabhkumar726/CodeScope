using System.Security.Cryptography;
using System.Text;
using CodeScope.AnalysisEngine;
using CodeScope.AnalysisEngine.Decompiler;
using CodeScope.AnalysisEngine.Metadata;
using CodeScope.AnalysisEngine.Rules;
using CodeScope.AnalysisEngine.Source;
using CodeScope.Application.Abstractions;
using CodeScope.Contracts.V1;
using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;
using CodeScope.Infrastructure;
using CodeScope.Infrastructure.Persistence;
using CodeScope.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCodeScopeInfrastructure(builder.Configuration);
builder.Services.AddSingleton<ManagedMetadataAnalyzer>();
builder.Services.AddSingleton<RoslynSourceAnalyzer>();
builder.Services.AddSingleton<StaticRuleAnalyzer>();
builder.Services.AddSingleton<DecompilerService>();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

if (builder.Configuration.GetValue("Worker:RunEmbedded", true))
{
    builder.Services.AddHostedService<EmbeddedAnalysisWorker>();
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("LocalUi", p =>
        p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod());
});

var app = builder.Build();

// Ensure DB schema exists and seed a default workspace on first run
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<CodeScopeDbContext>();
    await db.Database.EnsureCreatedAsync();

    if (!await db.Workspaces.AnyAsync())
    {
        var ws = new Workspace
        {
            Name = "Default Workshop",
            Description = "Local self-hosted workspace for inspecting authorized .NET assemblies and source snapshots."
        };
        ws.Projects.Add(new Project
        {
            Name = "Sample Investigations",
            Description = "Upload a managed .DLL, .EXE, .CS or source .ZIP to start an isolated static analysis run.",
            Tags = "dotnet,static-analysis"
        });
        db.Workspaces.Add(ws);
        await db.SaveChangesAsync();
    }
}

app.UseExceptionHandler();
app.UseCors("LocalUi");

// Security headers baseline (blueprint section 09)
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["Permissions-Policy"] = "geolocation=(), camera=(), microphone=()";
    await next();
});

app.MapOpenApi();

// Health endpoints
app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
app.MapGet("/health/ready", async (ICodeScopeRepository repo, CancellationToken ct) =>
{
    var dbOk = await repo.CheckDatabaseHealthAsync(ct);
    var dto = new SystemHealthDto(
        dbOk ? "Healthy" : "Degraded",
        "0.1.0",
        app.Environment.EnvironmentName,
        dbOk ? "connected" : "unreachable",
        app.Configuration.GetValue("Worker:RunEmbedded", true) ? "embedded-active" : "external-worker",
        DateTimeOffset.UtcNow);
    return dbOk ? Results.Ok(dto) : Results.Json(dto, statusCode: StatusCodes.Status503ServiceUnavailable);
});

var v1 = app.MapGroup("/api/v1");

// Workspaces
v1.MapGet("/workspaces", async (ICodeScopeRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetWorkspacesAsync(ct)));

v1.MapPost("/workspaces", async (CreateWorkspaceRequest req, ICodeScopeRepository repo, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Name))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["Workspace name is required."] });
    var created = await repo.CreateWorkspaceAsync(req, ct);
    return Results.Created($"/api/v1/workspaces/{created.Id}", created);
});

// Projects
v1.MapGet("/projects", async (Guid? workspaceId, ICodeScopeRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetProjectsAsync(workspaceId, ct)));

v1.MapGet("/projects/{id:guid}", async (Guid id, ICodeScopeRepository repo, CancellationToken ct) =>
{
    var project = await repo.GetProjectAsync(id, ct);
    return project is null ? Results.NotFound() : Results.Ok(project);
});

v1.MapPost("/projects", async (CreateProjectRequest req, ICodeScopeRepository repo, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Name))
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["Project name is required."] });
    var created = await repo.CreateProjectAsync(req, ct);
    return Results.Created($"/api/v1/projects/{created.Id}", created);
});

v1.MapDelete("/projects/{id:guid}", async (Guid id, ICodeScopeRepository repo, CancellationToken ct) =>
{
    var deleted = await repo.DeleteProjectAsync(id, ct);
    return deleted ? Results.NoContent() : Results.NotFound();
});

v1.MapGet("/audit-events", async (int limit = 100, ICodeScopeRepository repo = null!, CancellationToken ct = default) =>
    Results.Ok(await repo.GetAuditEventsAsync(limit, ct)));

v1.MapGet("/projects/{id:guid}/artifacts", async (Guid id, ICodeScopeRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetProjectArtifactsAsync(id, ct)));

// Artifact intake upload
v1.MapPost("/projects/{id:guid}/artifacts", async (
    Guid id,
    IFormFile file,
    ICodeScopeRepository repo,
    IArtifactIntakeService intake,
    IArtifactStorage storage,
    CancellationToken ct) =>
{
    var project = await repo.GetProjectAsync(id, ct);
    if (project is null) return Results.NotFound(new { error = "Project not found." });

    await using var stream = file.OpenReadStream();
    var validation = await intake.ValidateAndHashAsync(file.FileName, stream, ct);
    if (!validation.IsValid)
        return Results.BadRequest(new { error = validation.ErrorMessage });

    // Phase 2: SHA-256 duplicate detection scoped to project
    var existing = await repo.FindArtifactByHashAsync(id, validation.Sha256Hash, ct);
    if (existing is not null)
        return Results.Ok(existing);

    var artifactId = Guid.NewGuid();
    var storageKey = $"{id:N}/{artifactId:N}_{validation.SafeFileName}";
    await storage.SaveAsync(storageKey, stream, ct);

    var artifact = new Artifact
    {
        Id = artifactId,
        ProjectId = id,
        FileName = validation.SafeFileName,
        Sha256Hash = validation.Sha256Hash,
        SizeBytes = validation.SizeBytes,
        ContentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType,
        Classification = validation.Classification,
        StorageKey = storageKey
    };

    var dto = await repo.AddArtifactAsync(artifact, ct);
    return Results.Created($"/api/v1/projects/{id}/artifacts/{dto.Id}", dto);
}).DisableAntiforgery();

// Analysis runs
v1.MapGet("/analysis-runs", async (Guid? projectId, ICodeScopeRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetAnalysisRunsAsync(projectId, ct)));

v1.MapGet("/analysis-runs/compare", async (Guid baseRunId, Guid targetRunId, ICodeScopeRepository repo, CancellationToken ct) =>
{
    var diff = await repo.CompareRunsAsync(baseRunId, targetRunId, ct);
    return diff is null ? Results.NotFound(new { error = "One or both analysis runs were not found." }) : Results.Ok(diff);
});

v1.MapPost("/projects/{id:guid}/analysis-runs", async (
    Guid id,
    StartAnalysisRunRequest req,
    ICodeScopeRepository repo,
    CancellationToken ct) =>
{
    var artifact = await repo.GetArtifactEntityAsync(req.ArtifactId, ct);
    if (artifact is null || artifact.ProjectId != id)
        return Results.NotFound(new { error = "Artifact not found in this project." });

    var run = await repo.CreateAnalysisRunAsync(id, req.ArtifactId, req.EngineProfile, ct);
    return Results.Accepted($"/api/v1/analysis-runs/{run.Id}", run);
});

v1.MapGet("/analysis-runs/{id:guid}", async (Guid id, ICodeScopeRepository repo, CancellationToken ct) =>
{
    var run = await repo.GetAnalysisRunAsync(id, ct);
    return run is null ? Results.NotFound() : Results.Ok(run);
});

v1.MapPost("/analysis-runs/{id:guid}/cancel", async (Guid id, ICodeScopeRepository repo, CancellationToken ct) =>
{
    var ok = await repo.RequestCancelRunAsync(id, ct);
    return ok ? Results.Ok(new { cancelled = true }) : Results.NotFound();
});

// Assemblies, Types, Members & Decompile
v1.MapGet("/analysis-runs/{id:guid}/assemblies", async (Guid id, ICodeScopeRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetAssembliesAsync(id, ct)));

v1.MapGet("/analysis-runs/{id:guid}/search", async (Guid id, string? q, int limit = 50, ICodeScopeRepository repo = null!, CancellationToken ct = default) =>
    Results.Ok(await repo.SearchSymbolsAsync(id, q ?? string.Empty, limit, ct)));

v1.MapGet("/assemblies/{id:guid}/types", async (
    Guid id,
    string? search,
    int page = 1,
    int pageSize = 50,
    ICodeScopeRepository repo = null!,
    CancellationToken ct = default) =>
    Results.Ok(await repo.GetTypesAsync(id, search, page, pageSize, ct)));

v1.MapGet("/types/{id:guid}/members", async (Guid id, ICodeScopeRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetMembersAsync(id, ct)));

v1.MapGet("/members/{id:guid}/decompile", async (
    Guid id,
    ICodeScopeRepository repo,
    IArtifactStorage storage,
    DecompilerService decompiler,
    CancellationToken ct) =>
{
    var found = await repo.GetMemberForDecompileAsync(id, ct);
    if (found is null) return Results.NotFound();

    var localStorage = (LocalArtifactStorage)storage;
    var path = localStorage.ResolveSafePath(found.Value.Artifact.StorageKey);
    if (!File.Exists(path)) return Results.NotFound(new { error = "Artifact binary no longer available." });

    var result = decompiler.DecompileMethodByToken(
        path,
        found.Value.Member.Id,
        found.Value.Type.FullName,
        found.Value.Member.Name,
        found.Value.Member.MetadataToken);

    return Results.Ok(result);
});

v1.MapGet("/members/{id:guid}/il", async (
    Guid id,
    ICodeScopeRepository repo,
    IArtifactStorage storage,
    DecompilerService decompiler,
    CancellationToken ct) =>
{
    var found = await repo.GetMemberForDecompileAsync(id, ct);
    if (found is null) return Results.NotFound();

    var localStorage = (LocalArtifactStorage)storage;
    var path = localStorage.ResolveSafePath(found.Value.Artifact.StorageKey);
    if (!File.Exists(path)) return Results.NotFound(new { error = "Artifact binary no longer available." });

    var result = decompiler.DisassembleMethodIlByToken(
        path,
        found.Value.Member.Id,
        found.Value.Type.FullName,
        found.Value.Member.Name,
        found.Value.Member.MetadataToken);

    return Results.Ok(result);
});

// Dependencies & Findings
v1.MapGet("/analysis-runs/{id:guid}/dependencies", async (Guid id, ICodeScopeRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetDependencyGraphAsync(id, ct)));

v1.MapGet("/analysis-runs/{id:guid}/findings", async (Guid id, string? severity, ICodeScopeRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetFindingsAsync(id, severity, ct)));

v1.MapPatch("/findings/{id:guid}/review", async (Guid id, UpdateFindingReviewRequest req, ICodeScopeRepository repo, CancellationToken ct) =>
{
    var ok = await repo.UpdateFindingReviewStatusAsync(id, req.ReviewStatus, ct);
    return ok ? Results.Ok(new { updated = true, reviewStatus = req.ReviewStatus }) : Results.BadRequest(new { error = "Finding not found or invalid review status." });
});

// Reports
v1.MapGet("/reports", async (Guid? runId, ICodeScopeRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.GetReportsAsync(runId, ct)));

v1.MapPost("/analysis-runs/{id:guid}/reports", async (
    Guid id,
    GenerateReportRequest req,
    ICodeScopeRepository repo,
    IReportGenerator generator,
    IArtifactStorage storage,
    CancellationToken ct) =>
{
    var run = await repo.GetAnalysisRunAsync(id, ct);
    if (run is null) return Results.NotFound();

    var assemblies = await repo.GetAssembliesAsync(id, ct);
    var graph = await repo.GetDependencyGraphAsync(id, ct);
    var findings = await repo.GetFindingsAsync(id, null, ct);

    var formatKey = (req.Format ?? "json").Trim().ToLowerInvariant();
    var (format, content, ext) = formatKey switch
    {
        "html" => (ReportFormat.Html, generator.GenerateHtml(run, assemblies, graph, findings), "html"),
        "sarif" => (ReportFormat.Sarif, generator.GenerateSarif(run, findings), "sarif.json"),
        "sbom" or "cyclonedx" => (ReportFormat.CycloneDx, generator.GenerateCycloneDxSbom(run, assemblies, graph), "cdx.json"),
        _ => (ReportFormat.Json, generator.GenerateJson(run, assemblies, graph, findings), "json")
    };

    var bytes = Encoding.UTF8.GetBytes(content);
    var checksum = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    var reportId = Guid.NewGuid();
    var storageKey = $"reports/{reportId:N}.{ext}";

    await using (var ms = new MemoryStream(bytes))
    {
        await storage.SaveAsync(storageKey, ms, ct);
    }

    var saved = await repo.SaveReportAsync(new Report
    {
        Id = reportId,
        AnalysisRunId = id,
        Format = format,
        StorageKey = storageKey,
        Status = ReportStatus.Completed,
        Checksum = checksum
    }, ct);

    return Results.Created($"/api/v1/reports/{saved.Id}", saved);
});

v1.MapGet("/reports/{id:guid}/download", async (
    Guid id,
    ICodeScopeRepository repo,
    IArtifactStorage storage,
    CancellationToken ct) =>
{
    var report = await repo.GetReportEntityAsync(id, ct);
    if (report is null) return Results.NotFound();
    if (!await storage.ExistsAsync(report.StorageKey, ct)) return Results.NotFound();

    var stream = await storage.OpenReadAsync(report.StorageKey, ct);
    var contentType = report.Format switch
    {
        ReportFormat.Html => "text/html; charset=utf-8",
        ReportFormat.Sarif => "application/sarif+json; charset=utf-8",
        ReportFormat.CycloneDx => "application/vnd.cyclonedx+json; charset=utf-8",
        _ => "application/json; charset=utf-8"
    };
    var ext = report.Format switch
    {
        ReportFormat.Html => "html",
        ReportFormat.Sarif => "sarif.json",
        ReportFormat.CycloneDx => "cdx.json",
        _ => "json"
    };
    return Results.File(stream, contentType, $"codescope-report-{report.AnalysisRunId:N}.{ext}");
});

app.Run();

// Embedded background worker for single-process local development.
// In Docker Compose production, set Worker__RunEmbedded=false and run CodeScope.Worker container.
public sealed class EmbeddedAnalysisWorker(
    IServiceProvider serviceProvider,
    IOptions<SafeIntakeOptions> intakeOptions,
    ManagedMetadataAnalyzer metadataAnalyzer,
    RoslynSourceAnalyzer sourceAnalyzer,
    StaticRuleAnalyzer ruleAnalyzer,
    ILogger<EmbeddedAnalysisWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = serviceProvider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<CodeScopeDbContext>();
                var storage = (LocalArtifactStorage)scope.ServiceProvider.GetRequiredService<IArtifactStorage>();

                var run = await db.AnalysisRuns
                    .Include(r => r.Artifact)
                    .Include(r => r.Stages)
                    .Where(r => r.State == AnalysisRunState.Queued && !r.CancellationRequested)
                    .OrderBy(r => r.CreatedAt)
                    .FirstOrDefaultAsync(stoppingToken);

                if (run is null)
                {
                    await Task.Delay(750, stoppingToken);
                    continue;
                }

                await ProcessAsync(db, storage, run, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Embedded worker error.");
                await Task.Delay(2000, stoppingToken);
            }
        }
    }

    private async Task ProcessAsync(CodeScopeDbContext db, LocalArtifactStorage storage, AnalysisRun run, CancellationToken ct)
    {
        var jobDir = Path.Combine(Path.GetTempPath(), "codescope-jobs", run.Id.ToString("N"));
        Directory.CreateDirectory(jobDir);
        var hasWarnings = false;

        try
        {
            run.State = AnalysisRunState.Validating;
            run.StartedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);

            var artifactPath = storage.ResolveSafePath(run.Artifact!.StorageKey);
            await UpdateStage(db, run, "intake", AnalysisStageState.Completed, "codescope.intake",
                $"SHA-256 verified ({run.Artifact.Classification}).", ct);

            var extractDir = Path.Combine(jobDir, "extracted");
            if (run.Artifact.Classification == ArtifactClassification.SourceArchive)
            {
                var rep = SafeArchiveExtractor.ExtractSafely(artifactPath, extractDir, intakeOptions.Value);
                if (!rep.Succeeded)
                {
                    await UpdateStage(db, run, "extract", AnalysisStageState.Failed, "codescope.extractor", rep.Error ?? "Extraction failed", ct);
                    run.State = AnalysisRunState.Failed;
                    run.ErrorMessage = rep.Error;
                    run.CompletedAt = DateTimeOffset.UtcNow;
                    await db.SaveChangesAsync(ct);
                    return;
                }
                await UpdateStage(db, run, "extract", AnalysisStageState.Completed, "codescope.extractor",
                    $"Extracted {rep.ExtractedFiles} file(s).", ct);
            }
            else
            {
                await UpdateStage(db, run, "extract", AnalysisStageState.Skipped, "codescope.extractor", "Direct file input.", ct);
            }

            run.State = AnalysisRunState.Analyzing;
            await db.SaveChangesAsync(ct);

            var context = new AnalysisContext
            {
                AnalysisRunId = run.Id,
                ArtifactPath = artifactPath,
                OriginalFileName = run.Artifact.FileName,
                ArtifactHash = run.Artifact.Sha256Hash,
                Classification = run.Artifact.Classification,
                WorkingDirectory = extractDir,
                EngineProfile = run.EngineProfile
            };

            foreach (var (key, analyzer) in new (string, IArtifactAnalyzer)[]
                     { ("metadata", metadataAnalyzer), ("source", sourceAnalyzer), ("rules", ruleAnalyzer) })
            {
                var profile = (context.EngineProfile ?? "full").ToLowerInvariant();
                var shouldSkip = profile switch
                {
                    "quick" => key == "rules",
                    "metadata" => key is "source" or "rules",
                    "source" => key is "metadata" or "rules",
                    _ => false
                };

                if (shouldSkip)
                {
                    await UpdateStage(db, run, key, AnalysisStageState.Skipped, analyzer.AnalyzerId, $"Skipped by engine profile '{profile}'.", ct);
                    continue;
                }

                var res = await analyzer.AnalyzeAsync(context, ct);
                context.Assemblies.AddRange(res.Assemblies);
                context.Dependencies.AddRange(res.Dependencies);
                context.Findings.AddRange(res.Findings);
                context.Metrics.AddRange(res.Metrics);
                if (res.HasWarnings || !res.Succeeded) hasWarnings = true;
                var st = res.Skipped ? AnalysisStageState.Skipped
                    : !res.Succeeded ? AnalysisStageState.Failed
                    : res.HasWarnings ? AnalysisStageState.CompletedWithWarnings
                    : AnalysisStageState.Completed;
                await UpdateStage(db, run, key, st, analyzer.AnalyzerId, res.Summary, ct);
            }

            db.Assemblies.AddRange(context.Assemblies);
            db.Dependencies.AddRange(context.Dependencies);
            db.Findings.AddRange(context.Findings);
            db.Metrics.AddRange(context.Metrics);
            await UpdateStage(db, run, "persist", AnalysisStageState.Completed, "codescope.persist", "Snapshot saved.", ct);

            run.State = hasWarnings ? AnalysisRunState.CompletedWithWarnings : AnalysisRunState.Completed;
            run.CompletedAt = DateTimeOffset.UtcNow;
            run.Summary = $"{context.Assemblies.Count} assembly/unit(s), {context.Dependencies.Count} edge(s), {context.Findings.Count} finding(s).";
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            run.State = AnalysisRunState.Failed;
            run.ErrorMessage = ex.Message;
            run.CompletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(CancellationToken.None);
        }
        finally
        {
            try { if (Directory.Exists(jobDir)) Directory.Delete(jobDir, true); } catch { }
        }
    }

    private static async Task UpdateStage(CodeScopeDbContext db, AnalysisRun run, string key, AnalysisStageState state, string analyzerId, string diag, CancellationToken ct)
    {
        var stage = run.Stages.FirstOrDefault(s => s.StageKey == key);
        if (stage is null) return;
        stage.State = state;
        stage.ProgressPercent = 100;
        stage.AnalyzerId = analyzerId;
        stage.AnalyzerVersion = "1.0.0";
        stage.Diagnostics = diag;
        stage.StartedAt ??= DateTimeOffset.UtcNow;
        stage.CompletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}

public partial class Program { }
