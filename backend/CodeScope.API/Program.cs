using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using CodeScope.API.Hubs;
using CodeScope.AnalysisEngine;
using CodeScope.AnalysisEngine.Decompiler;
using CodeScope.AnalysisEngine.Metadata;
using CodeScope.AnalysisEngine.Rules;
using CodeScope.AnalysisEngine.Source;
using CodeScope.Application.Abstractions;
using CodeScope.Application.Services;
using CodeScope.Contracts.V1;
using CodeScope.Domain.Entities;
using CodeScope.Domain.Enums;
using CodeScope.Infrastructure;
using CodeScope.Infrastructure.Auth;
using CodeScope.Infrastructure.Persistence;
using CodeScope.Infrastructure.Storage;
using Microsoft.AspNetCore.SignalR;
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
builder.Services.AddSignalR();
builder.Services.AddSingleton(new SessionTokenService(builder.Configuration["Auth:TokenSecret"]));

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

// Optional enforced auth + role check middleware (Auth:Required=true in shared/prod deployments)
app.Use(async (ctx, next) =>
{
    var config = ctx.RequestServices.GetRequiredService<IConfiguration>();
    var tokens = ctx.RequestServices.GetRequiredService<SessionTokenService>();
    var path = ctx.Request.Path.Value ?? string.Empty;

    if (path.StartsWith("/api/v1/", StringComparison.OrdinalIgnoreCase) &&
        !path.StartsWith("/api/v1/auth/", StringComparison.OrdinalIgnoreCase))
    {
        var authHeader = ctx.Request.Headers.Authorization.ToString();
        var token = authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? authHeader[7..].Trim() : authHeader;
        var parsed = tokens.ValidateToken(token);

        if (parsed is not null)
        {
            ctx.Items["UserRole"] = parsed.Value.Role;
            ctx.Items["Username"] = parsed.Value.Username;
        }
        else if (config.GetValue("Auth:Required", false))
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        if (ctx.Request.Method.Equals("DELETE", StringComparison.OrdinalIgnoreCase) &&
            parsed is not null &&
            parsed.Value.Role is not ("Owner" or "Admin"))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
    }

    await next();
});

app.MapOpenApi();
app.MapHub<AnalysisHub>("/hubs/analysis");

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

// Auth endpoints (local-first; first registered user becomes Owner)
v1.MapGet("/auth/status", async (CodeScopeDbContext db, IConfiguration config, CancellationToken ct) =>
{
    var count = await db.Users.CountAsync(ct);
    var hasAdmin = await db.Users.AnyAsync(u => u.Role == WorkspaceRole.Owner || u.Role == WorkspaceRole.Admin, ct);
    return Results.Ok(new AuthStatusDto(config.GetValue("Auth:Required", false), count, hasAdmin));
});

v1.MapPost("/auth/register", async (RegisterRequest req, CodeScopeDbContext db, SessionTokenService tokens, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(req.Username) || string.IsNullOrWhiteSpace(req.Password) || req.Password.Length < 6)
        return Results.BadRequest(new { error = "Username is required and password must be at least 6 characters." });

    var normalized = req.Username.Trim().ToLowerInvariant();
    if (await db.Users.AnyAsync(u => u.Username == normalized, ct))
        return Results.Conflict(new { error = "Username already exists." });

    var isFirst = !await db.Users.AnyAsync(ct);
    var user = new UserAccount
    {
        Username = normalized,
        DisplayName = string.IsNullOrWhiteSpace(req.DisplayName) ? req.Username.Trim() : req.DisplayName.Trim(),
        PasswordHash = PasswordHasher.Hash(req.Password),
        Role = isFirst ? WorkspaceRole.Owner : WorkspaceRole.Analyst
    };
    db.Users.Add(user);
    db.AuditEvents.Add(new AuditEvent { Actor = user.Username, Action = "auth.registered", Target = user.Id.ToString(), Context = user.Role.ToString() });
    await db.SaveChangesAsync(ct);

    var token = tokens.CreateToken(user.Id, user.Username, user.Role.ToString());
    return Results.Created($"/api/v1/auth/me", new AuthResponseDto(token, new AuthUserDto(user.Id, user.Username, user.DisplayName, user.Role.ToString())));
});

v1.MapPost("/auth/login", async (LoginRequest req, CodeScopeDbContext db, SessionTokenService tokens, CancellationToken ct) =>
{
    var normalized = (req.Username ?? string.Empty).Trim().ToLowerInvariant();
    var user = await db.Users.FirstOrDefaultAsync(u => u.Username == normalized, ct);
    if (user is null || !PasswordHasher.Verify(req.Password ?? string.Empty, user.PasswordHash))
        return Results.Unauthorized();

    db.AuditEvents.Add(new AuditEvent { Actor = user.Username, Action = "auth.login", Target = user.Id.ToString(), Context = "success" });
    await db.SaveChangesAsync(ct);
    var token = tokens.CreateToken(user.Id, user.Username, user.Role.ToString());
    return Results.Ok(new AuthResponseDto(token, new AuthUserDto(user.Id, user.Username, user.DisplayName, user.Role.ToString())));
});

v1.MapGet("/auth/me", async (HttpRequest req, CodeScopeDbContext db, SessionTokenService tokens, CancellationToken ct) =>
{
    var auth = req.Headers.Authorization.ToString();
    var token = auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..].Trim() : auth;
    var parsed = tokens.ValidateToken(token);
    if (parsed is null) return Results.Unauthorized();
    var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == parsed.Value.UserId, ct);
    return user is null ? Results.Unauthorized() : Results.Ok(new AuthUserDto(user.Id, user.Username, user.DisplayName, user.Role.ToString()));
});

v1.MapGet("/auth/users", async (CodeScopeDbContext db, CancellationToken ct) =>
{
    var users = await db.Users.AsNoTracking()
        .OrderBy(u => u.Username)
        .Select(u => new AuthUserDto(u.Id, u.Username, u.DisplayName, u.Role.ToString()))
        .ToListAsync(ct);
    return Results.Ok(users);
});

v1.MapPatch("/auth/users/{id:guid}/role", async (Guid id, UpdateUserRoleRequest req, HttpContext http, CodeScopeDbContext db, CancellationToken ct) =>
{
    if (http.Items.TryGetValue("UserRole", out var callerRole) && callerRole is string r && r is not ("Owner" or "Admin"))
        return Results.Forbid();

    if (!Enum.TryParse<WorkspaceRole>(req.Role, true, out var newRole))
        return Results.BadRequest(new { error = "Invalid role." });

    var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
    if (user is null) return Results.NotFound();
    user.Role = newRole;
    db.AuditEvents.Add(new AuditEvent { Actor = http.Items["Username"]?.ToString() ?? "system", Action = "user.role_updated", Target = user.Id.ToString(), Context = $"{user.Username} -> {newRole}" });
    await db.SaveChangesAsync(ct);
    return Results.Ok(new AuthUserDto(user.Id, user.Username, user.DisplayName, user.Role.ToString()));
});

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

v1.MapDelete("/analysis-runs/{id:guid}", async (Guid id, ICodeScopeRepository repo, CancellationToken ct) =>
{
    var ok = await repo.DeleteAnalysisRunAsync(id, ct);
    return ok ? Results.NoContent() : Results.NotFound();
});

v1.MapDelete("/artifacts/{id:guid}", async (Guid id, ICodeScopeRepository repo, IArtifactStorage storage, CancellationToken ct) =>
{
    var storageKey = await repo.DeleteArtifactAsync(id, ct);
    if (storageKey is null) return Results.NotFound();
    await storage.DeleteAsync(storageKey, ct);
    return Results.NoContent();
});

v1.MapPost("/ops/retention-sweep", async (ICodeScopeRepository repo, CancellationToken ct) =>
    Results.Ok(await repo.RunRetentionSweepAsync(ct)));

v1.MapGet("/analysis-runs/{id:guid}/modernization", async (Guid id, ICodeScopeRepository repo, CancellationToken ct) =>
{
    var assessment = await repo.GetModernizationAssessmentAsync(id, ct);
    return assessment is null ? Results.NotFound() : Results.Ok(assessment);
});

v1.MapGet("/analysis-runs/{id:guid}/events-stream", async (Guid id, ICodeScopeRepository repo, HttpContext ctx, CancellationToken ct) =>
{
    ctx.Response.Headers.ContentType = "text/event-stream";
    ctx.Response.Headers.CacheControl = "no-cache";
    while (!ct.IsCancellationRequested)
    {
        var run = await repo.GetAnalysisRunAsync(id, ct);
        if (run is null) break;
        await ctx.Response.WriteAsync($"data: {run.State}\n\n", ct);
        await ctx.Response.Body.FlushAsync(ct);
        if (run.State is "Completed" or "CompletedWithWarnings" or "Failed" or "Cancelled")
            break;
        await Task.Delay(1000, ct);
    }
});

v1.MapGet("/analysis-runs/compare", async (Guid baseRunId, Guid targetRunId, ICodeScopeRepository repo, CancellationToken ct) =>
{
    var diff = await repo.CompareRunsAsync(baseRunId, targetRunId, ct);
    return diff is null ? Results.NotFound(new { error = "One or both analysis runs were not found." }) : Results.Ok(diff);
});

v1.MapGet("/analysis-runs/api-diff", async (Guid baseRunId, Guid targetRunId, ICodeScopeRepository repo, CancellationToken ct) =>
{
    var diff = await repo.CompareApiSurfaceAsync(baseRunId, targetRunId, ct);
    return diff is null ? Results.NotFound(new { error = "One or both analysis runs were not found." }) : Results.Ok(diff);
});

v1.MapGet("/analysis-runs/{id:guid}/source-files", async (Guid id, CodeScopeDbContext db, IArtifactStorage storage, CancellationToken ct) =>
{
    var run = await db.AnalysisRuns.AsNoTracking().Include(r => r.Artifact).FirstOrDefaultAsync(r => r.Id == id, ct);
    if (run?.Artifact is null) return Results.NotFound();
    var path = ((LocalArtifactStorage)storage).ResolveSafePath(run.Artifact.StorageKey);
    if (!File.Exists(path)) return Results.NotFound();

    var entries = new List<SourceFileEntryDto>();
    if (run.Artifact.Classification == ArtifactClassification.SourceArchive)
    {
        using var zip = ZipFile.OpenRead(path);
        foreach (var e in zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name) &&
            (e.FullName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ||
             e.FullName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) ||
             e.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
             e.FullName.EndsWith(".sln", StringComparison.OrdinalIgnoreCase))).Take(200))
        {
            entries.Add(new SourceFileEntryDto(e.FullName.Replace('\\', '/'), e.Length));
        }
    }
    else if (run.Artifact.Classification is ArtifactClassification.CSharpSource or ArtifactClassification.Project or ArtifactClassification.Solution)
    {
        entries.Add(new SourceFileEntryDto(run.Artifact.FileName, run.Artifact.SizeBytes));
    }
    return Results.Ok(entries);
});

v1.MapGet("/analysis-runs/{id:guid}/source-content", async (Guid id, string file, CodeScopeDbContext db, IArtifactStorage storage, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(file) || file.Contains("..")) return Results.BadRequest(new { error = "Invalid file path." });
    var run = await db.AnalysisRuns.AsNoTracking().Include(r => r.Artifact).FirstOrDefaultAsync(r => r.Id == id, ct);
    if (run?.Artifact is null) return Results.NotFound();
    var path = ((LocalArtifactStorage)storage).ResolveSafePath(run.Artifact.StorageKey);
    if (!File.Exists(path)) return Results.NotFound();

    string text;
    if (run.Artifact.Classification == ArtifactClassification.SourceArchive)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), file.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase));
        if (entry is null) return Results.NotFound();
        using var sr = new StreamReader(entry.Open());
        text = await sr.ReadToEndAsync(ct);
    }
    else
    {
        text = await File.ReadAllTextAsync(path, ct);
    }

    const int maxChars = 64_000;
    var truncated = text.Length > maxChars;
    if (truncated) text = text[..maxChars];
    var lang = file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) ? "csharp" : "text";
    return Results.Ok(new SourceFileContentDto(file, lang, text, truncated));
});

v1.MapGet("/analysis-runs/{id:guid}/config-inventory", async (Guid id, CodeScopeDbContext db, IArtifactStorage storage, CancellationToken ct) =>
{
    var run = await db.AnalysisRuns.AsNoTracking().Include(r => r.Artifact).FirstOrDefaultAsync(r => r.Id == id, ct);
    if (run?.Artifact is null) return Results.NotFound();
    var path = ((LocalArtifactStorage)storage).ResolveSafePath(run.Artifact.StorageKey);
    if (!File.Exists(path)) return Results.NotFound();

    var results = new List<ConfigKeyEntryDto>();
    if (run.Artifact.Classification == ArtifactClassification.SourceArchive)
    {
        using var zip = ZipFile.OpenRead(path);
        foreach (var e in zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name) &&
            e.Name.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) &&
            e.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).Take(10))
        {
            using var sr = new StreamReader(e.Open());
            var text = await sr.ReadToEndAsync(ct);
            results.AddRange(ConfigInventoryExtractor.ExtractRedacted(e.FullName.Replace('\\', '/'), text));
        }
    }
    return Results.Ok(results);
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
    ReportFormat format;
    byte[] bytes;
    string ext;
    switch (formatKey)
    {
        case "html":
            format = ReportFormat.Html;
            bytes = Encoding.UTF8.GetBytes(generator.GenerateHtml(run, assemblies, graph, findings));
            ext = "html";
            break;
        case "sarif":
            format = ReportFormat.Sarif;
            bytes = Encoding.UTF8.GetBytes(generator.GenerateSarif(run, findings));
            ext = "sarif.json";
            break;
        case "sbom":
        case "cyclonedx":
            format = ReportFormat.CycloneDx;
            bytes = Encoding.UTF8.GetBytes(generator.GenerateCycloneDxSbom(run, assemblies, graph));
            ext = "cdx.json";
            break;
        case "pdf":
            format = ReportFormat.Pdf;
            bytes = PdfReportGenerator.Generate(run, assemblies, graph, findings);
            ext = "pdf";
            break;
        case "md":
        case "markdown":
            format = ReportFormat.Markdown;
            bytes = Encoding.UTF8.GetBytes(generator.GenerateMarkdown(run, assemblies, graph, findings));
            ext = "md";
            break;
        default:
            format = ReportFormat.Json;
            bytes = Encoding.UTF8.GetBytes(generator.GenerateJson(run, assemblies, graph, findings));
            ext = "json";
            break;
    }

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
        ReportFormat.Pdf => "application/pdf",
        ReportFormat.Markdown => "text/markdown; charset=utf-8",
        _ => "application/json; charset=utf-8"
    };
    var ext = report.Format switch
    {
        ReportFormat.Html => "html",
        ReportFormat.Sarif => "sarif.json",
        ReportFormat.CycloneDx => "cdx.json",
        ReportFormat.Pdf => "pdf",
        ReportFormat.Markdown => "md",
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
    IHubContext<AnalysisHub> hubContext,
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

                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(60));
                var res = await analyzer.AnalyzeAsync(context, timeoutCts.Token);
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
            await hubContext.Clients.Group(AnalysisHub.GroupName(run.Id)).SendAsync("RunUpdated", run.Id, run.State.ToString(), ct);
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

    private async Task UpdateStage(CodeScopeDbContext db, AnalysisRun run, string key, AnalysisStageState state, string analyzerId, string diag, CancellationToken ct)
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
        await hubContext.Clients.Group(AnalysisHub.GroupName(run.Id)).SendAsync("RunUpdated", run.Id, run.State.ToString(), ct);
    }
}

public partial class Program { }
